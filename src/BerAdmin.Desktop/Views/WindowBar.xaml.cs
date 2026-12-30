using System;
using System.Windows;
using System.Windows.Controls;

namespace BerAdmin.Desktop.Views;

/// <summary>The top of every window: on which computer it works and as whom, and Windows' own window for the same.</summary>
public partial class WindowBar : UserControl
{
    private IConnectedComputer? computer;

    public WindowBar() => InitializeComponent();

    internal void Attach(IConnectedComputer on)
    {
        computer = on;
        App.LanguageChanged += Render;
        Render();
    }

    public void Detach() => App.LanguageChanged -= Render;

    internal Button Add(string key, Action click)
    {
        var button = Ui.Button(key, (_, _) => click());
        button.Margin = new Thickness(8, 0, 0, 0);
        button.Padding = new Thickness(12, 5, 12, 5);
        Buttons.Children.Add(button);
        return button;
    }

    /// <summary>What happens to the connection of this window.</summary>
    internal void Say(string text, string light = "Good")
    {
        Note.Text = text;
        Note.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Light.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, light);
    }

    private void Render()
    {
        if (computer is null) return;
        Computer.Text = Titles.Name(computer);
        Details.Text = computer.IsHere ? App.Text("SessionLocal") + " · " + computer.AccountName
            : string.Format(App.Text("SessionDetails"), computer.Endpoint.Address, computer.AccountName, computer.Route);
    }
}
