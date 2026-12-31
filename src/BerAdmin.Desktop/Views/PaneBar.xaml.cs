using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace BerAdmin.Desktop.Views;

/// <summary>
/// The top of every pane. In the main window it leads back and says what the pane is; in a window of its own, whose title
/// says that, it names the computer and the account.
/// </summary>
public partial class PaneBar : UserControl
{
    private IConnectedComputer? computer;

    public PaneBar() => InitializeComponent();

    internal event Action? BackAsked;
    internal event Action? MoveAsked;

    internal void Attach(IConnectedComputer on)
    {
        computer = on;
        App.LanguageChanged += Render;
        Render();
    }

    public void Detach() => App.LanguageChanged -= Render;

    /// <param name="session">The light says how the connection of the pane is doing.</param>
    internal void Stand(PanePlace where, bool session)
    {
        static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        var own = where == PanePlace.Window;
        Visibility = When(where != PanePlace.Beside);
        Back.Visibility = Heading.Visibility = When(!own);
        Computer.Visibility = Details.Visibility = When(own);
        Light.Visibility = When(own || session);
        Mark(Move, own);
    }

    /// <summary>The button that takes a pane out of the main window, or back into it.</summary>
    internal static void Mark(Button button, bool own)
    {
        button.Content = own ? "\uE73F" : "\uE8A7";
        button.SetResourceReference(ToolTipProperty, own ? "PutBack" : "TakeOut");
        button.SetResourceReference(AutomationProperties.NameProperty, own ? "PutBack" : "TakeOut");
    }

    internal Button Add(string key, Action click)
    {
        var button = Ui.Button(key, (_, _) => click());
        button.Margin = new Thickness(8, 0, 0, 0);
        button.Padding = new Thickness(12, 6, 12, 6);
        Buttons.Children.Add(button);
        return button;
    }

    /// <summary>What happens to the connection of this pane.</summary>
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

    private void BackClick(object sender, RoutedEventArgs e) => BackAsked?.Invoke();
    private void MoveClick(object sender, RoutedEventArgs e) => MoveAsked?.Invoke();
}
