using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

public enum AppPage { Target, Overview, Tools, Commands, Accounts, History }

public partial class MainWindow : Window
{
    private IConnectedComputer? computer;

    public MainWindow()
    {
        InitializeComponent();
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
        Tools.CommandRequested += id =>
        {
            Navigate(AppPage.Commands);
            Commands.Run(id);
        };
        SourceInitialized += (_, _) => ApplyTitleBar();
        Closed += (_, _) =>
        {
            TargetPage.Stop();
            StopPages();
            computer?.Dispose();
        };
    }

    /// <summary>Points the pages at a connected computer, or at this one when there is none.</summary>
    internal void Open(IConnectedComputer? next)
    {
        StopPages();
        computer?.Dispose();
        computer = next;
        WorkspaceName.Text = next?.Snapshot.ComputerName ?? Environment.MachineName;
        Session.Attach(next);
        Overview.Attach(next);
        Tools.Attach(next);
        Commands.Attach(next);
        Workspace.Visibility = Visibility.Visible;
        Navigate(AppPage.Overview);
        ShowSession();
    }

    /// <summary>Ends the connection: nothing on the pages works towards the computer any more.</summary>
    internal void Leave()
    {
        StopPages();
        computer?.Dispose();
        computer = null;
        Workspace.Visibility = Visibility.Collapsed;
        Navigate(AppPage.Target);
        TargetPage.Left();
    }

    private void StopPages()
    {
        Session.Stop();
        Overview.Stop();
        Tools.Stop();
        Commands.Stop();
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
        Session.ClearNote();
        ShowSession();
    }

    private void ShowSession() => Session.Visibility = When(Workspace.Visibility == Visibility.Visible &&
        (NavOverview.IsChecked == true || NavTools.IsChecked == true || NavCommands.IsChecked == true));

    private void LanguageClick(object sender, RoutedEventArgs e) => App.SetLanguage(!App.English);

    private void ThemeClick(object sender, RoutedEventArgs e)
    {
        App.SetTheme(!App.Dark);
        ApplyTitleBar();
    }

    private void ApplyTitleBar()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        int dark = App.Dark ? 1 : 0;
        // DWMWA_USE_IMMERSIVE_DARK_MODE; older Windows ignores the attribute and returns an error code.
        _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
