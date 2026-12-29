using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace BerAdmin.Desktop.Views;

/// <param name="Name">The heading of the column, or the name of the entry.</param>
internal sealed record Detail(string Name, string Value);

/// <summary>Everything that is known about one entry, as a table whose values can be selected and copied.</summary>
public partial class DetailsWindow : Window
{
    private readonly IReadOnlyList<Detail> details;

    internal DetailsWindow(string heading, string source, IReadOnlyList<Detail> details)
    {
        this.details = details;
        InitializeComponent();
        Title = heading;
        Heading.Text = heading;
        Heading.ToolTip = heading;
        Source.Text = source;
        foreach (var detail in details) Add(detail);
        SourceInitialized += (_, _) => Ui.TitleBar(this);
    }

    /// <summary>For checks: the boxes in which the values can be selected.</summary>
    internal IReadOnlyList<TextBox> Values => Table.Children.OfType<TextBox>().ToArray();

    private void Add(Detail detail)
    {
        var row = Table.RowDefinitions.Count;
        Table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // Lines and every second row in another color make it a table; the cells themselves stay plain.
        var back = new Border { BorderThickness = new Thickness(0, 0, 0, 1) };
        back.SetResourceReference(Border.BorderBrushProperty, "Line");
        if (row % 2 == 1) back.SetResourceReference(Border.BackgroundProperty, "Bg");
        Grid.SetColumnSpan(back, 3);
        var label = new TextBlock { Text = detail.Name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 9, 12, 9) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var value = new TextBox
        {
            Text = detail.Value, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(4, 9, 4, 9), VerticalAlignment = VerticalAlignment.Top, IsReadOnlyCaretVisible = true
        };
        AutomationProperties.SetName(value, detail.Name);
        var copy = new Button { Content = "\uE8C8", Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(4, 4, 8, 4), VerticalAlignment = VerticalAlignment.Top, FontSize = 12, IsEnabled = detail.Value.Length > 0 };
        copy.SetResourceReference(FontFamilyProperty, "Icons");
        copy.SetResourceReference(ToolTipProperty, "CopyValue");
        AutomationProperties.SetName(copy, App.Text("CopyValue") + ": " + detail.Name);
        copy.Click += (_, _) => Say(Ui.TryCopy(detail.Value), detail.Name);
        foreach (var (cell, column) in new (UIElement, int)[] { (back, 0), (label, 0), (value, 1), (copy, 2) })
        {
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, column);
            Table.Children.Add(cell);
        }
    }

    private void Say(bool copied, string what) => Note.Text = what + ": " + App.Text(copied ? "Copied" : "CopyFailed");

    internal string AllText => string.Join(Environment.NewLine, details.Select(d => d.Name + "\t" + d.Value));

    private void CopyAllClick(object sender, RoutedEventArgs e) => Say(Ui.TryCopy(AllText), Title);

    // It is not a dialog, so that several can be compared; the button's own Escape works in dialogs only.
    private void CloseClick(object sender, RoutedEventArgs e) => Close();
    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }
}
