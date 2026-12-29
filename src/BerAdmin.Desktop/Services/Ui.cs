using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace BerAdmin.Desktop;

/// <summary>Small helpers for views that build their content from the ready-made catalogs.</summary>
internal static class Ui
{
    /// <summary>A text block that follows language switches.</summary>
    public static TextBlock Text(string key, string? style = null, Thickness? margin = null)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.TextProperty, key);
        if (style is not null) block.SetResourceReference(FrameworkElement.StyleProperty, style);
        if (margin is {} m) block.Margin = m;
        return block;
    }

    public static Button Button(string key, RoutedEventHandler click, bool primary = false)
    {
        var button = new Button { Margin = new Thickness(0, 0, 8, 0) };
        button.SetResourceReference(ContentControl.ContentProperty, key);
        if (primary) button.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
        button.Click += click;
        return button;
    }

    public static Border Panel(UIElement child)
    {
        var border = new Border { Child = child };
        border.SetResourceReference(FrameworkElement.StyleProperty, "Panel");
        return border;
    }

    public static Border Badge(string key, string brush)
    {
        var text = Text(key);
        text.FontSize = 11;
        text.SetResourceReference(TextBlock.ForegroundProperty, brush);
        var border = new Border
        {
            Child = text, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(0, 0, 6, 0)
        };
        border.SetResourceReference(Border.BorderBrushProperty, brush);
        return border;
    }

    /// <summary>The frame of a window in the colors of the theme.</summary>
    public static void TitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int dark = App.Dark ? 1 : 0;
        // DWMWA_USE_IMMERSIVE_DARK_MODE; older Windows ignores the attribute and returns an error code.
        _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    /// <summary>"1,4 GB", in the units of Windows.</summary>
    public static string Bytes(double bytes, CultureInfo culture)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];
        var unit = 0;
        for (; bytes >= 1000 && unit < units.Length - 1; unit++) bytes /= 1024;
        return bytes.ToString(unit == 0 || bytes >= 100 ? "0" : bytes >= 10 ? "0.#" : "0.##", culture) + " " + units[unit];
    }

    /// <summary>Puts other rows into a table and keeps the order that the user chose by clicking a heading, with its arrow.</summary>
    public static void Fill(DataGrid grid, System.Collections.IEnumerable rows)
    {
        var sorting = grid.Items.SortDescriptions.ToArray();
        grid.ItemsSource = rows;
        foreach (var sort in sorting)
        {
            grid.Items.SortDescriptions.Add(sort);
            foreach (var column in grid.Columns.Where(c => c.SortMemberPath == sort.PropertyName)) column.SortDirection = sort.Direction;
        }
    }

    /// <summary>The element around the one that was clicked.</summary>
    public static T? Above<T>(object source) where T : DependencyObject
    {
        for (var at = source as DependencyObject; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is T found) return found;
        return null;
    }

    public static bool Confirm(Window? owner, string title, string message)
    {
        var result = owner is null
            ? MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    public static bool TryCopy(string text)
    {
        // Another process can hold the clipboard for a moment.
        try { Clipboard.SetText(text); return true; }
        catch (ExternalException) { return false; }
    }
}
