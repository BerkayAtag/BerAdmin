using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

internal sealed record TypeChoice(RegistryType Type, string Name);

/// <summary>Changes a registry value or makes a new one.</summary>
public partial class ValueWindow : Window
{
    /// <param name="value">Null for a new one.</param>
    public ValueWindow(string key, RegistryValue? value)
    {
        InitializeComponent();
        Title = App.Text(value is null ? "RegistryNewValue" : "RegistryEdit");
        Place.Text = key;
        ValueName.Text = value is null ? "" : value.Name.Length == 0 ? App.Text("RegistryDefault") : value.Name;
        Type.ItemsSource = RegistryValue.Writable.Select(t => new TypeChoice(t, RegistryValue.TypeName(t))).ToArray();
        Type.SelectedItem = Type.Items.OfType<TypeChoice>().FirstOrDefault(t => t.Type == (value?.Type ?? RegistryType.Text));
        Data.Text = value?.Editable ?? "";
        ValueName.IsEnabled = Type.IsEnabled = value is null;
        name = value?.Name;
        Ready();
        Loaded += (_, _) => { if (value is null) ValueName.Focus(); else { Data.Focus(); Data.SelectAll(); } };
        SourceInitialized += (_, _) => Ui.TitleBar(this);
    }

    private readonly string? name;
    private RegistryType Chosen => (Type.SelectedItem as TypeChoice)?.Type ?? RegistryType.Text;

    /// <summary>Null while what was typed is not a value of the chosen type.</summary>
    internal RegistryValue? Entered
    {
        get
        {
            var called = name ?? ValueName.Text;
            if (name is null && called.Length == 0) return null;
            try { return new(called, Chosen, RegistryValue.Parse(Chosen, Data.Text)); }
            catch (FormatException) { return null; }
        }
    }

    public static RegistryValue? Ask(Window? owner, string key, RegistryValue? value)
    {
        var window = new ValueWindow(key, value) { Owner = owner };
        return window.ShowDialog() == true ? window.Entered : null;
    }

    private void Ready()
    {
        if (Accept is null || Hint is null) return;
        // Enter goes to the next line where there can be several.
        Data.AcceptsReturn = Chosen is RegistryType.Lines or RegistryType.Binary;
        Data.MinHeight = Data.AcceptsReturn ? 120 : 0;
        Hint.Text = App.Text(Chosen switch { RegistryType.Number or RegistryType.LongNumber => "RegistryHintNumber", RegistryType.Lines => "RegistryHintLines", RegistryType.Binary => "RegistryHintBinary", _ => "RegistryHintText" });
        Accept.IsEnabled = Entered is not null;
    }

    private void NameChanged(object sender, TextChangedEventArgs e) => Ready();
    private void TypeChanged(object sender, SelectionChangedEventArgs e) => Ready();
    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
