using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <param name="Account">Null for the Windows user who runs BerAdmin.</param>
public sealed record AccountChoice(string Name, string Detail, AdminAccount? Account);

/// <summary>The first page: which computer, and as whom.</summary>
public partial class TargetView : UserControl
{
    private CancellationTokenSource? active;
    private Desk? tests;

    internal event Action<IConnectedComputer>? Connected;
    /// <summary>This computer as the user who sits here.</summary>
    public event Action? LocalRequested;
    public event Action? AccountRequested;

    /// <summary>Replaced by the checks, which have no computer to connect to.</summary>
    internal Func<string, AdminAccount?, Action<string>, CancellationToken, Task<IConnectedComputer>> Connector { get; set; }

    /// <summary>The same for this computer with a chosen account.</summary>
    internal Func<AdminAccount, Action<string>, CancellationToken, Task<IConnectedComputer>> LocalConnector { get; set; }

    /// <summary>Asked before another connection takes the place of the one that is open.</summary>
    internal Func<bool> MayLeave { get; set; } = () => true;

    public TargetView()
    {
        InitializeComponent();
        Connector = async (input, account, step, cancellation) => await RemoteComputer.ConnectAsync(input, account, App.Accounts.Password,
            () => PsExecWindow.ObtainAsync(Window.GetWindow(this)), step, cancellation);
        LocalConnector = async (account, step, cancellation) => await AccountComputer.ConnectAsync(account, App.Accounts.Password,
            Window.GetWindow(this) is { } window ? new System.Windows.Interop.WindowInteropHelper(window).Handle : IntPtr.Zero, step, cancellation);
        foreach (var command in Toolbox.Commands.Where(c => c.NeedsTarget))
        {
            var button = Ui.Button("Cmd_" + command.Id, async (_, _) => await TestAsync(command));
            button.Margin = new Thickness(0, 0, 8, 8);
            button.SetResourceReference(ToolTipProperty, "Cmd_" + command.Id + "_Desc");
            Tests.Children.Add(button);
        }
        App.Accounts.Changed += () => ShowAccounts(null);
        App.LanguageChanged += () => ShowAccounts((Account.SelectedItem as AccountChoice)?.Account?.Name ?? "");
        ShowAccounts(null);
        UpdateButtons();
        Loaded += (_, _) => Host.Focus();
        IsVisibleChanged += async (_, _) => { if (IsVisible) await LookForToolAsync(); };
    }

    /// <summary>Offers one account, after it was added on its own page.</summary>
    public void Select(string? name)
    {
        ShowAccounts(name);
        Host.Focus();
    }

    /// <summary>The connection was closed from another page.</summary>
    public void Left()
    {
        Result.Visibility = Visibility.Collapsed;
        Host.Focus();
        Host.SelectAll();
    }

    /// <summary>Cancels whatever this page is still doing.</summary>
    public void Stop()
    {
        active?.Cancel();
        tests?.Dispose();
        tests = null;
    }

    /// <param name="name">What to select; null for the account of the last connection, empty for the Windows session.</param>
    private void ShowAccounts(string? name)
    {
        var choices = App.Accounts.Accounts.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new AccountChoice(a.Name, a.Display, a))
            .Append(new(App.Text("AccountSession"), Environment.UserDomainName + @"\" + Environment.UserName, null)).ToArray();
        Account.ItemsSource = choices;
        name ??= App.Accounts.Last;
        Account.SelectedItem = choices.FirstOrDefault(c => c.Account is not null && c.Name == name) ?? choices[^1];
    }

    /// <summary>What a connection needs can be brought along before the first one.</summary>
    internal async Task LookForToolAsync() =>
        ToolMissing.Visibility = (await PsExec.FindAsync()).Path is null ? Visibility.Visible : Visibility.Collapsed;

    private async void AddToolClick(object sender, RoutedEventArgs e)
    {
        await PsExecWindow.ObtainAsync(Window.GetWindow(this));
        await LookForToolAsync();
    }

    private void HostChanged(object sender, TextChangedEventArgs e)
    {
        if (Connect is null) return;
        Result.Visibility = Visibility.Collapsed;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var valid = LabAccess.Select(Host.Text) is not null;
        var idle = active is null;
        Form.IsEnabled = Local.IsEnabled = idle;
        Connect.IsEnabled = idle && Host.Text.Trim().Length > 0;
        Cancel.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        Tests.IsEnabled = valid;
    }

    private void Show(string text, bool bad = false)
    {
        Result.Text = text;
        Result.SetResourceReference(TextBlock.ForegroundProperty, bad ? "Bad" : "Text");
        Result.Visibility = Visibility.Visible;
        // The button for this computer stands further down.
        Result.BringIntoView();
    }

    private async void ConnectClick(object sender, RoutedEventArgs e)
    {
        if (active is not null) return;
        var typed = Host.Text.Trim();
        if (LabAccess.IsThisComputer(typed)) { await OpenHereAsync(); return; }
        if (LabAccess.Select(typed) is null) { Show(App.Text("Invalid"), bad: true); return; }
        if (!MayLeave()) return;
        await OpenAsync(typed, Chosen, (step, cancellation) => Connector(typed, Chosen, step, cancellation));
    }

    private AdminAccount? Chosen => (Account.SelectedItem as AccountChoice)?.Account;

    /// <summary>This computer. Windows ignores an account on the way from a computer to itself, so the account works here directly.</summary>
    private async Task OpenHereAsync()
    {
        if (active is not null) return;
        if (Chosen is not { } account) { LocalRequested?.Invoke(); return; }
        if (!MayLeave()) return;
        await OpenAsync(Environment.MachineName, account, (step, cancellation) => LocalConnector(account, step, cancellation));
    }

    private async Task OpenAsync(string typed, AdminAccount? account, Func<Action<string>, CancellationToken, Task<IConnectedComputer>> connect)
    {
        using var run = new CancellationTokenSource();
        active = run;
        UpdateButtons();
        IConnectedComputer? computer = null;
        try
        {
            computer = await connect(step => Dispatcher.Invoke(() => Show(App.Text(step))), run.Token);
            run.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            computer?.Dispose();
            computer = null;
            Show(App.Text("ConnectCanceled"));
        }
        catch (Exception error) when (error is RemoteFailure or InventoryNameException or TimeoutException or FormatException or IOException or Win32Exception)
        {
            var text = ConnectedComputerExtensions.Explain(error);
            Show(text, bad: true);
            App.Log.Add(new(DateTimeOffset.Now, App.Text("NavTarget"), typed + (account is null ? "" : " (" + account.Name + ")"), text, ""));
        }
        finally
        {
            active = null;
            UpdateButtons();
        }
        if (computer is null) { await LookForToolAsync(); return; }
        Show(computer.IsHere ? string.Format(App.Text("HereDone"), computer.AccountName) : string.Format(App.Text("ConnectDone"), computer.Snapshot.ComputerName));
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(App.Text("NavTarget"), computer), typed, Result.Text, ""));
        try { App.Accounts.Remember(account?.Name ?? ""); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* Only the preselection of next time. */ }
        Connected?.Invoke(computer);
    }

    /// <summary>One place for all of them: what was asked last is what matters.</summary>
    private async Task TestAsync(ReadyCommand command)
    {
        try
        {
            var (plan, state) = await command.PlanAsync(Host.Text, true, CancellationToken.None);
            if (plan is null) { Show(App.Text(state.ToString()), bad: true); return; }
            if (tests is null)
            {
                tests = new Desk(null);
                tests.Shown += pane =>
                {
                    foreach (var old in TestPlace.Children.OfType<Pane>().Where(p => p != pane).ToArray()) old.Close();
                    if (pane.Parent is null) TestPlace.Children.Add(pane);
                    pane.Stand(PanePlace.Beside);
                    TestPlace.Visibility = Visibility.Visible;
                    TestPlace.BringIntoView();
                };
                tests.Left += pane =>
                {
                    TestPlace.Children.Remove(pane);
                    if (TestPlace.Children.Count == 0) TestPlace.Visibility = Visibility.Collapsed;
                };
            }
            tests.Run(plan);
        }
        catch (ArgumentException) { Show(App.Text("Invalid"), bad: true); }
    }
    /// <summary>For checks.</summary>
    internal CommandPane? Test => tests?.Commands.LastOrDefault();

    private void CancelClick(object sender, RoutedEventArgs e) => active?.Cancel();
    private async void LocalClick(object sender, RoutedEventArgs e) => await OpenHereAsync();
    private void AddAccountClick(object sender, RoutedEventArgs e) => AccountRequested?.Invoke();
}
