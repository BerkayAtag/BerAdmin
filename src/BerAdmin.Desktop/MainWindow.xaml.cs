using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BerAdmin.Core;
using BerAdmin.Desktop.Views;

namespace BerAdmin.Desktop;

public enum AppPage { Target, Overview, Tools, Commands, Accounts, History }

public partial class MainWindow : Window
{
    /// <summary>What was opened over each page of a computer, the last one in front. Going back takes that one away.</summary>
    private readonly Dictionary<AppPage, List<Pane>> trails = new() { [AppPage.Overview] = [], [AppPage.Tools] = [], [AppPage.Commands] = [] };
    private AppPage page;
    private bool arrived;
    private Desk? desk;

    public MainWindow()
    {
        InitializeComponent();
        Confirm = message => Ui.Confirm(this, "BerAdmin", message);
        App.Accounts.Load();
        TargetPage.Connected += Open;
        TargetPage.MayLeave = MayEnd;
        TargetPage.LocalRequested += () => { if (MayEnd()) Open(null); };
        TargetPage.AccountRequested += () =>
        {
            Navigate(AppPage.Accounts);
            AccountsPage.StartNew(returning: true);
        };
        AccountsPage.Returned += name =>
        {
            TargetPage.Select(name);
            Navigate(AppPage.Target);
        };
        Session.CloseRequested += () => { if (MayEnd()) Leave(); };
        Overview.ScenarioRequested += id =>
        {
            Navigate(AppPage.Commands);
            Commands.ShowScenario(id);
        };
        SourceInitialized += (_, _) => Ui.TitleBar(this);
        // The keys and the mouse button that go back everywhere else.
        KeyDown += (_, e) => { if (e.Key == Key.BrowserBack || e.Key == Key.System && e.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt) e.Handled = Back(); };
        PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) e.Handled = Back(); };
        Closing += (_, e) =>
        {
            var live = Desk.Live;
            e.Cancel = live.Length > 0 && !Confirm(string.Format(App.Text("CloseWithSessions"), string.Join(Environment.NewLine, live.Select(p => "• " + p.Title)))) ||
                ScriptDraft.Kept.Unsaved && !Confirm(string.Format(App.Text("CloseWithScript"), ScriptDraft.Kept.Name));
        };
        Closed += (_, _) =>
        {
            TargetPage.Stop();
            Disconnect();
            foreach (var window in Application.Current.Windows.OfType<Window>().Where(w => w != this).ToArray()) window.Close();
            FilesPanel.Forget();
        };
    }

    /// <summary>Replaced in checks, where nobody answers a question.</summary>
    internal Func<string, bool> Confirm { get; set; }
    /// <summary>What is open for the computer that the pages work on.</summary>
    internal Desk? Desk => desk;
    /// <summary>What stands over the page.</summary>
    internal Pane? Front => trails.TryGetValue(page, out var trail) ? trail.LastOrDefault() : null;
    internal AppPage Page => page;

    /// <summary>Points the pages at a connected computer, or at this one when there is none.</summary>
    internal void Open(IConnectedComputer? next)
    {
        Disconnect();
        desk = new Desk(next);
        desk.Shown += Put;
        desk.Left += Take;
        WorkspaceName.Text = next?.Snapshot.ComputerName ?? Environment.MachineName;
        Session.Attach(desk);
        Overview.Attach(next);
        Tools.Attach(desk);
        Commands.Attach(desk);
        Workspace.Visibility = Visibility.Visible;
        Navigate(AppPage.Overview);
        Lay();
    }

    /// <summary>Command lines and Remote Desktop in this window end with the connection, and so does a script in any window; that is asked first.</summary>
    private bool MayEnd()
    {
        var lost = Desk.Live.Where(p => p.Own is null || !p.IsSession).ToArray();
        return lost.Length == 0 || Confirm(string.Format(App.Text("LeaveWithSessions"), string.Join(Environment.NewLine, lost.Select(p => "• " + p.Title))));
    }

    /// <summary>Ends the connection: nothing works towards the computer any more.</summary>
    internal void Leave()
    {
        Disconnect();
        Workspace.Visibility = Visibility.Collapsed;
        Navigate(AppPage.Target);
        TargetPage.Left();
    }

    private void Disconnect()
    {
        Overview.Stop();
        Tools.Stop();
        desk?.Dispose();
        desk = null;
    }

    // ----- What stands over the pages.

    /// <summary>Puts a pane in front of the page that is shown. A command stays beside the list it was started from.</summary>
    private void Put(Pane pane)
    {
        // The other pages belong to no computer.
        if (!trails.ContainsKey(page)) Navigate(AppPage.Tools);
        Forget(pane);
        if (pane is CommandPane command)
        {
            if (page == AppPage.Commands && Front is null)
            {
                Stage.Children.Remove(pane);
                Commands.Put(command);
                return;
            }
            Commands.Take(command);
        }
        if (!Stage.Children.Contains(pane)) Stage.Children.Add(pane);
        pane.BackAsked -= Return;
        pane.BackAsked += Return;
        pane.Stand(PanePlace.Page);
        trails[page].Add(pane);
        Lay();
        pane.Enter();
    }

    /// <summary>A pane was closed, or stands in a window of its own now.</summary>
    private void Take(Pane pane)
    {
        Forget(pane);
        pane.BackAsked -= Return;
        Stage.Children.Remove(pane);
        pane.Visibility = Visibility.Visible;
        if (pane is CommandPane command) Commands.Take(command);
        Lay();
    }

    private void Forget(Pane pane)
    {
        foreach (var trail in trails.Values) trail.Remove(pane);
    }

    private void Return() => Back();

    /// <summary>To what was there before.</summary>
    /// <returns>False when the page itself is shown already.</returns>
    internal bool Back()
    {
        if (Front is not { } pane) return false;
        Forget(pane);
        // What goes on in it goes on out of sight, and the button that has opened it brings it back.
        if (pane.Keeps) Lay(); else pane.Close();
        Front?.Enter();
        return true;
    }

    private void Lay()
    {
        var front = Front;
        foreach (UIElement pane in Stage.Children) pane.Visibility = When(pane == front);
        Stage.Visibility = When(front is not null);
        TargetPage.Visibility = When(page == AppPage.Target);
        Overview.Visibility = When(page == AppPage.Overview && front is null);
        Tools.Visibility = When(page == AppPage.Tools && front is null);
        Commands.Visibility = When(page == AppPage.Commands && front is null);
        AccountsPage.Visibility = When(page == AppPage.Accounts);
        History.Visibility = When(page == AppPage.History);
        Session.Visibility = When(Workspace.Visibility == Visibility.Visible && trails.ContainsKey(page));
    }

    // ----- The pages.

    private RadioButton Entry(AppPage of) => of switch
    {
        AppPage.Overview => NavOverview, AppPage.Commands => NavCommands, AppPage.Tools => NavTools,
        AppPage.Accounts => NavAccounts, AppPage.History => NavHistory, _ => NavTarget
    };

    public void Navigate(AppPage to) => Entry(to).IsChecked = true;

    private static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void NavigationChanged(object sender, RoutedEventArgs e)
    {
        if (History is null) return;
        page = Enum.GetValues<AppPage>().First(p => Entry(p) == sender);
        // The click that has led here follows at once; see below.
        arrived = true;
        Dispatcher.BeginInvoke(() => arrived = false);
        Lay();
    }

    /// <summary>A click on the page that is shown already leads back to its beginning.</summary>
    private void NavigationClick(object sender, RoutedEventArgs e)
    {
        if (arrived) return;
        while (Back()) { }
    }

    private void LanguageClick(object sender, RoutedEventArgs e) => App.SetLanguage(!App.English);

    private void ThemeClick(object sender, RoutedEventArgs e)
    {
        App.SetTheme(!App.Dark);
        foreach (Window window in Application.Current.Windows) Ui.TitleBar(window);
    }
}
