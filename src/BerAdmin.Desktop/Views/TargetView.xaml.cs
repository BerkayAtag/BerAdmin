using System;
using System.Threading;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

public partial class TargetView : UserControl
{
    private CancellationTokenSource? active;
    private MachineInventory? inventory;
    private ListPage? page;
    private ListKind? SelectedKind => Sections?.SelectedIndex switch
    {
        1 => ListKind.Services, 2 => ListKind.Processes, 3 => ListKind.Applications, 4 => ListKind.Sessions,
        5 => ListKind.SystemEvents, 6 => ListKind.ApplicationEvents, 7 => ListKind.ConfigMgr, 8 => ListKind.BigFix, 9 => ListKind.BitLocker,
        10 => ListKind.Updates, 11 => ListKind.ScheduledTasks, 12 => ListKind.ComputerPolicy, _ => null
    };
    private void ClearResults()
    {
        inventory = null;
        page = null;
        if (Details is not null) Details.Text = "";
        if (InventoryResultText is not null) InventoryResultText.Text = "";
        if (ListGrid is not null)
        {
            ListGrid.ItemsSource = null;
            ListGrid.Visibility = Visibility.Collapsed;
        }
    }
    private void SectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Sections || Inventory is null) return;
        InvalidateCheck();
        Inventory.SetResourceReference(ContentControl.ContentProperty, SelectedKind.HasValue ? "ReadList" : "InventoryAction");
        SectionHelp?.SetResourceReference(TextBlock.TextProperty, SelectedKind switch
        {
            ListKind.Sessions => "SessionsHelp",
            ListKind.SystemEvents or ListKind.ApplicationEvents => "EventsHelp",
            ListKind.ConfigMgr or ListKind.BigFix => "ClientServiceHelp",
            ListKind.BitLocker => "BitLockerHelp", ListKind.Updates => "UpdatesHelp",
            ListKind.ScheduledTasks => "ScheduledTasksHelp", ListKind.ComputerPolicy => "ComputerPolicyHelp", _ => "InventoryHelp"
        });
        Refresh();
    }
    private Window Owner => Window.GetWindow(this);

    public TargetView()
    {
        InitializeComponent();
        foreach (var command in Toolbox.Commands.Where(c => c.NeedsTarget))
        {
            var button = Ui.Button("Cmd_" + command.Id, async (_, _) => await RunRemoteAsync(command));
            button.Margin = new Thickness(0, 0, 8, 8);
            button.SetResourceReference(ToolTipProperty, "Cmd_" + command.Id + "_Desc");
            RemoteCommands.Children.Add(button);
        }
        App.LanguageChanged += () =>
        {
            RenderInventory();
            RenderPage();
        };
    }

    /// <summary>Cancels whatever this page is still doing.</summary>
    public void Stop()
    {
        InvalidateCheck();
        RemoteOutput.Stop();
    }

    private async Task RunRemoteAsync(ReadyCommand command)
    {
        if (!RemoteCommands.IsEnabled || active is not null) return;
        CommandPlan? plan = null;
        using (var run = new CancellationTokenSource())
        {
            active = run;
            UpdateButtons();
            Status("VerifyClient");
            try
            {
                var (ready, state) = await command.PlanAsync(Host.Text, Consent.IsChecked == true, run.Token);
                if (active != run) return;
                plan = ready;
                Status(plan is null ? state.ToString() : LabAccess.Select(Host.Text)!.Kind.ToString());
            }
            catch (ArgumentException) { if (active == run) Status("Invalid"); }
            finally
            {
                if (active == run) { active = null; UpdateButtons(); }
            }
        }
        if (plan is not null) await RemoteOutput.RunAsync(plan);
    }

    private void InvalidateCheck()
    {
        var old = active;
        active = null;
        old?.Cancel();
        ClearResults();
    }
    private void InputChanged(object sender, TextChangedEventArgs e)
    {
        if (Consent is null) return;
        InvalidateCheck();
        RemoteOutput.Stop();
        Consent.IsChecked = false;
        Refresh();
    }
    private void ConsentChanged(object sender, RoutedEventArgs e)
    {
        bool canceled = active is not null;
        InvalidateCheck();
        if (Consent.IsChecked != true) RemoteOutput?.Stop();
        Refresh();
        if (canceled) Status("Canceled");
    }
    private void Refresh()
    {
        if (Probe is null || Result is null) return;
        var target = LabAccess.Select(Host.Text);
        UpdateButtons();

        Status(Host.Text.Length == 0 ? "Idle" : target?.Kind.ToString() ?? "Invalid");
    }
    private void UpdateButtons()
    {
        var target = LabAccess.Select(Host.Text);
        bool ready = Consent.IsChecked == true && active is null;
        Probe.IsEnabled = ready && target is not null;
        Inventory.IsEnabled = ready && target is { Kind: not TargetKind.Hostname };
        Clients.IsEnabled = ready && target is not null;
        RemoteCommands.IsEnabled = Consent.IsChecked == true && target is not null;
    }
    private void Status(string key) => Result.SetResourceReference(TextBlock.TextProperty, key);
    private void InventoryStatus(string key) => InventoryResultText.SetResourceReference(TextBlock.TextProperty, key);

    private async void ClientClick(object sender, RoutedEventArgs e)
    {
        if (active is not null || !Clients.IsEnabled) return;
        HandoffKind kind;
        if (sender == ShareC) kind = HandoffKind.ShareC;
        else if (sender == ShareD) kind = HandoffKind.ShareD;
        else if (sender == Rdp) kind = HandoffKind.Rdp;
        else if (sender == ComputerManagement) kind = HandoffKind.ComputerManagement;
        else if (sender == ServiceConsole) kind = HandoffKind.ServiceConsole;
        else if (sender == EventViewer) kind = HandoffKind.EventViewer;
        else if (sender == Assist) kind = HandoffKind.RemoteAssistance;
        else if (sender == RemotePowerShell) kind = HandoffKind.PowerShell;
        else if (sender == RemoteCmd) kind = HandoffKind.CommandPrompt;
        else return;
        using var run = new CancellationTokenSource();
        active = run;
        ClearResults();
        UpdateButtons();
        Status("VerifyClient");
        bool Confirm(InventoryEndpoint endpoint)
        {
            if (active != run) return false;
            string title = (string)((Button)sender).Content;
            string text = string.Format((string)FindResource("ConfirmClient"), title, endpoint.Fqdn, endpoint.Address);
            return MessageBox.Show(Owner, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) == MessageBoxResult.Yes && active == run;
        }
        try
        {
            bool launched = await Handoff.RunAsync(Host.Text, Consent.IsChecked == true, kind, Confirm,
                new WindowsClientLauncher(App.Text("ShellClosed")), run.Token);
            if (active == run) Status(launched ? "ClientStarted" : "Canceled");
            if (launched) App.Log.Add(new(DateTimeOffset.Now, (string)((Button)sender).Content, Host.Text.Trim(), App.Text("ClientStarted"), ""));
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (active == run) Status(error switch
            {
                InventoryNameException name => name.Key, TimeoutException => "DnsTimedOut", _ => "ClientFailed"
            });
        }
        finally
        {
            if (active == run) { active = null; UpdateButtons(); }
        }
    }
    private async void CheckClick(object sender, RoutedEventArgs e)
    {
        if (!Probe.IsEnabled || active is not null) return;
        using var run = new CancellationTokenSource();
        active = run;
        UpdateButtons();
        ClearResults();
        Status("Checking");
        try
        {
            var state = await LabAccess.CheckAsync(Host.Text, Consent.IsChecked == true, run.Token);
            if (active == run) Status(state.ToString());
        }
        finally
        {
            if (active == run) { active = null; UpdateButtons(); }
        }
    }
    private async void InventoryClick(object sender, RoutedEventArgs e)
    {
        if (!Inventory.IsEnabled || active is not null) return;
        using var run = new CancellationTokenSource();
        active = run;
        UpdateButtons();
        ClearResults();
        InventoryStatus("InventoryReading");
        try
        {
            var provider = new WindowsInventoryProvider();
            if (SelectedKind is {} kind)
            {
                var result = await InventoryReader.ReadListAsync(Host.Text, Consent.IsChecked == true, kind, provider, run.Token);
                if (active != run) return;
                page = result;
                RenderPage();
            }
            else
            {
                var data = await InventoryReader.ReadAsync(Host.Text, Consent.IsChecked == true, provider, run.Token);
                if (active != run) return;
                inventory = data;
                RenderInventory();
                InventoryStatus("InventoryDone");
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (active == run) InventoryStatus(error switch
            {
                InventoryNameException name => name.Key, TimeoutException => "InventoryTimeout",
                InventoryFailure { Key: "PermissionDenied" } when SelectedKind is ListKind.Services or ListKind.Processes or ListKind.Applications or ListKind.Sessions
                    or ListKind.SystemEvents or ListKind.ApplicationEvents or ListKind.ConfigMgr or ListKind.BigFix or ListKind.BitLocker
                    => SelectedKind.Value + "Denied",
                InventoryFailure failure => failure.Key,
                _ => "ProviderFailed"
            });
        }
        finally
        {
            if (active == run) { active = null; UpdateButtons(); }
        }
    }
    private void RenderPage()
    {
        if (page is null) return;
        ListGrid.Columns.Clear();
        void AddColumn(string label, string property) => ListGrid.Columns.Add(new DataGridTextColumn
        {
            Header = FindResource(label), Binding = new System.Windows.Data.Binding(property)
        });
        AddColumn(page.Kind switch
        {
            ListKind.Sessions => "Account", ListKind.SystemEvents or ListKind.ApplicationEvents => "TimeUtc",
            ListKind.BitLocker => "Volume", _ => "ItemName"
        }, "Name");
        if (page.Kind is ListKind.Services or ListKind.ConfigMgr or ListKind.BigFix)
        {
            AddColumn("ServiceState", "Detail");
            AddColumn("StartMode", "Extra");
        }
        else if (page.Kind is ListKind.SystemEvents or ListKind.ApplicationEvents)
        {
            AddColumn("SourceId", "Detail");
            AddColumn("EventType", "Extra");
        }
        else if (page.Kind == ListKind.BitLocker)
        {
            AddColumn("ProtectConvert", "Detail");
            AddColumn("LockCode", "Extra");
        }
        else if (page.Kind == ListKind.Sessions)
        {
            AddColumn("LogonId", "Detail");
            AddColumn("LogonType", "Extra");
        }
        else if (page.Kind == ListKind.Updates) AddColumn("InstalledOn", "Detail");
        else if (page.Kind == ListKind.ScheduledTasks)
        {
            AddColumn("TaskPath", "Detail");
            AddColumn("TaskState", "Extra");
        }
        else if (page.Kind == ListKind.ComputerPolicy)
        {
            AddColumn("PolicyGuid", "Detail");
            AddColumn("Version", "Extra");
        }
        else if (page.Kind == ListKind.Processes) AddColumn("ProcessId", "Detail");
        else
        {
            AddColumn("Version", "Detail");
            AddColumn("RegistryView", "Extra");
        }
        ListGrid.ItemsSource = page.Rows;
        ListGrid.Visibility = Visibility.Visible;
        InventoryResultText.Text = string.Format((string)FindResource(page.Truncated ? "LimitedCount" : "RowCount"), page.Rows.Length);
    }
    private void RenderInventory()
    {
        if (inventory is not {} data) return;
        var culture = System.Globalization.CultureInfo.GetCultureInfo(App.English ? "en-US" : "tr-TR");
        string GiB(ulong bytes) => (bytes / 1073741824m).ToString("N2", culture) + " GiB";
        string Label(string key) => (string)FindResource(key);
        var rows = new System.Collections.Generic.List<string>
        {
            data.Windows + " " + data.Version,
            Label("Boot") + "  " + data.LastBootUtc,
            "CPU  " + string.Join(", ", data.Cpu),
            "RAM  " + GiB(data.RamBytes),
            Label("Drives")
        };
        foreach (var disk in data.Disks)
            rows.Add(disk.Name + "  " + GiB(disk.SizeBytes) + " · " + Label("Free") + " " + GiB(disk.FreeBytes));
        if (data.Disks.Length == 0) rows.Add(Label("NoDrives"));
        Details.Text = string.Join(Environment.NewLine, rows);
    }
}
