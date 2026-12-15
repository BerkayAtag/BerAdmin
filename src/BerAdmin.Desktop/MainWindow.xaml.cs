using System;
using System.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

public partial class MainWindow : Window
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
    private bool english;
    private void ClearResults()
    {
        inventory = null;
        page = null;
        if (Details is not null) Details.Text = "";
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
    public MainWindow() { InitializeComponent(); Closed += (_, _) => InvalidateCheck(); }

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
        Consent.IsChecked = false;
        Refresh();
    }
    private void ConsentChanged(object sender, RoutedEventArgs e)
    {
        bool canceled = active is not null;
        InvalidateCheck();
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
        Clients.IsEnabled = Inventory.IsEnabled;
    }
    private void Status(string key) => Result.SetResourceReference(TextBlock.TextProperty, key);

    private async void ClientClick(object sender, RoutedEventArgs e)
    {
        if (active is not null || !Clients.IsEnabled) return;
        HandoffKind kind;
        if (sender == ShareC) kind = HandoffKind.ShareC;
        else if (sender == ShareD) kind = HandoffKind.ShareD;
        else if (sender == Rdp) kind = HandoffKind.Rdp;
        else if (sender == ComputerManagement) kind = HandoffKind.ComputerManagement;
        else if (sender == ServiceConsole) kind = HandoffKind.ServiceConsole;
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
            return MessageBox.Show(this, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) == MessageBoxResult.Yes && active == run;
        }
        try
        {
            bool launched = await Handoff.RunAsync(Host.Text, Consent.IsChecked == true, kind, Confirm,
                new WindowsClientLauncher(), run.Token);
            if (active == run) Status(launched ? "ClientStarted" : "Canceled");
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
        Status("InventoryReading");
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
                Status("InventoryDone");
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (active == run) Status(error switch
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
        Result.Text = string.Format((string)FindResource(page.Truncated ? "LimitedCount" : "RowCount"), page.Rows.Length);
    }
    private void RenderInventory()
    {
        if (inventory is not {} data) return;
        var culture = System.Globalization.CultureInfo.GetCultureInfo(english ? "en-US" : "tr-TR");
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
    private void LanguageClick(object sender, RoutedEventArgs e)
    {
        english = !english;
        var path = english ? "Strings/EN.xaml" : "Strings/TR.xaml";
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var strings = dictionaries.First(d => d.Contains("ConsentText"));
        dictionaries[dictionaries.IndexOf(strings)] = new ResourceDictionary
        {
            Source = new Uri("/BerAdmin.Desktop;component/" + path, UriKind.Relative)
        };
        RenderInventory();
        RenderPage();
    }
    private void ThemeClick(object sender, RoutedEventArgs e)
    {
        var app = Application.Current;
#pragma warning disable WPF0001 // WPF Fluent theme switch, isolated for SDK compatibility.
        app.ThemeMode = app.ThemeMode == ThemeMode.Dark ? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001
    }
}
