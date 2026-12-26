using System.Windows;
using System.Windows.Controls;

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
        catch (System.Runtime.InteropServices.ExternalException) { return false; }
    }
}
