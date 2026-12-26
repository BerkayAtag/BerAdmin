using System;
using System.Linq;
using System.Text;
using System.Windows;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

public partial class App : Application
{
    static App() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static SessionLog Log { get; } = new();
    public static bool English { get; private set; }
    public static bool Dark { get; private set; }

    /// <summary>Raised after the language changes so views can redraw text they build in code.</summary>
    public static event Action? LanguageChanged;

    public static void SetLanguage(bool english)
    {
        English = english;
        Swap("ConsentText", $"Strings/{(english ? "EN" : "TR")}.xaml");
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
