using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

public partial class App : Application
{
    static App()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Word.Translate = Text;
        PolicyReport.Names = () => PolicyNames.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "PolicyDefinitions"), English ? "en-US" : "tr-TR");
    }

    public static SessionLog Log { get; } = new();
    internal static AccountBook Accounts { get; set; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BerAdmin", "accounts.dat"), new WindowsProtector());
    public static bool English { get; private set; }
    public static bool Dark { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // One failed action should not take the window, its session log and any running command with it.
        DispatcherUnhandledException += (_, error) =>
        {
            // The checks collect errors themselves; nobody would close the message there.
            if (error.Handled) return;
            error.Handled = true;
            MessageBox.Show(Text("UnexpectedError") + Environment.NewLine + Environment.NewLine + error.Exception.Message,
                "BerAdmin", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        base.OnStartup(e);
    }

    /// <summary>Raised after the language changes so views can redraw text they build in code.</summary>
    public static event Action? LanguageChanged;

    public static void SetLanguage(bool english)
    {
        English = english;
        Swap("WorkspaceLabel", $"Strings/{(english ? "EN" : "TR")}.xaml");
        LanguageChanged?.Invoke();
    }

    public static void SetTheme(bool dark)
    {
        Dark = dark;
        Swap("Bg", $"Theme/{(dark ? "Dark" : "Light")}.xaml");
    }

    public static string Text(string key) => Current.TryFindResource(key) as string ?? key;

    private static void Swap(string marker, string path)
    {
        var dictionaries = Current.Resources.MergedDictionaries;
        var old = dictionaries.First(d => d.Contains(marker));
        dictionaries[dictionaries.IndexOf(old)] = new ResourceDictionary
        {
            Source = new Uri("/BerAdmin.Desktop;component/" + path, UriKind.Relative)
        };
    }
}
