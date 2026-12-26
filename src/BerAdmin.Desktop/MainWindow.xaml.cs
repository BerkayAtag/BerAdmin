using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace BerAdmin.Desktop;

public enum AppPage { Overview, Target, Commands, Tools, History }

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Overview.ScenarioRequested += id =>
        {
            Navigate(AppPage.Commands);
            Commands.ShowScenario(id);
        };
        SourceInitialized += (_, _) => ApplyTitleBar();
        Closed += (_, _) =>
        {
            TargetPage.Stop();
            Commands.Stop();
        };
    }

    public void Navigate(AppPage page) => (page switch
    {
        AppPage.Target => NavTarget, AppPage.Commands => NavCommands, AppPage.Tools => NavTools,
        AppPage.History => NavHistory, _ => NavOverview
    }).IsChecked = true;

    private void NavigationChanged(object sender, RoutedEventArgs e)
    {
        if (Overview is null || History is null) return;
        static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        Overview.Visibility = When(sender == NavOverview);
        TargetPage.Visibility = When(sender == NavTarget);
        Commands.Visibility = When(sender == NavCommands);
        Tools.Visibility = When(sender == NavTools);
        History.Visibility = When(sender == NavHistory);
    }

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
