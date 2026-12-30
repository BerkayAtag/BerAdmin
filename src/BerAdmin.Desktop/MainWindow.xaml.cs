using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;
using BerAdmin.Desktop.Views;

namespace BerAdmin.Desktop;

public enum AppPage { Target, Overview, Tools, Commands, Accounts, History }

public partial class MainWindow : Window
{
    private Desk? desk;

    public MainWindow()
    {
        InitializeComponent();
        Confirm = message => Ui.Confirm(this, "BerAdmin", message);
        App.Accounts.Load();
        TargetPage.Connected += Open;
        TargetPage.LocalRequested += () => Open(null);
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
        Session.CloseRequested += Leave;
        Overview.ScenarioRequested += id =>
        {
            Navigate(AppPage.Commands);
            Commands.ShowScenario(id);
        };
        SourceInitialized += (_, _) => Ui.TitleBar(this);
        Closing += (_, e) =>
        {
            var live = Desk.Live;
            if (live.Length > 0 && !Confirm(string.Format(App.Text("CloseWithSessions"), string.Join(Environment.NewLine, live.Select(w => "• " + w.Title))))) e.Cancel = true;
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
    /// <summary>The windows of the computer that the pages work on.</summary>
    internal Desk? Desk => desk;

    /// <summary>Points the pages at a connected computer, or at this one when there is none.</summary>
    internal void Open(IConnectedComputer? next)
    {
        Disconnect();
        desk = new Desk(next);
        WorkspaceName.Text = next?.Snapshot.ComputerName ?? Environment.MachineName;
        Session.Attach(desk);
        Overview.Attach(next);
        Tools.Attach(desk);
        Commands.Attach(desk);
        Workspace.Visibility = Visibility.Visible;
        Navigate(AppPage.Overview);
        ShowSession();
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

    public void Navigate(AppPage page) => (page switch
    {
        AppPage.Overview => NavOverview, AppPage.Commands => NavCommands, AppPage.Tools => NavTools,
        AppPage.Accounts => NavAccounts, AppPage.History => NavHistory, _ => NavTarget
    }).IsChecked = true;

    private static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void NavigationChanged(object sender, RoutedEventArgs e)
    {
        if (History is null) return;
        TargetPage.Visibility = When(sender == NavTarget);
        Overview.Visibility = When(sender == NavOverview);
        Tools.Visibility = When(sender == NavTools);
        Commands.Visibility = When(sender == NavCommands);
        AccountsPage.Visibility = When(sender == NavAccounts);
        History.Visibility = When(sender == NavHistory);
        ShowSession();
    }

    private void ShowSession() => Session.Visibility = When(Workspace.Visibility == Visibility.Visible &&
        (NavOverview.IsChecked == true || NavTools.IsChecked == true || NavCommands.IsChecked == true));

    private void LanguageClick(object sender, RoutedEventArgs e) => App.SetLanguage(!App.English);

    private void ThemeClick(object sender, RoutedEventArgs e)
    {
        App.SetTheme(!App.Dark);
        foreach (Window window in Application.Current.Windows) Ui.TitleBar(window);
    }
}
