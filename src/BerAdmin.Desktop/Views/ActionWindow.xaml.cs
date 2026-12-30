using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>Asks before something is ended or removed, and for the account or password that an action needs.</summary>
public partial class ActionWindow : Window
{
    private readonly RowAction action;

    /// <param name="name">What the action works on.</param>
    public ActionWindow(RowAction action, ListRow row, string name, string computer)
    {
        this.action = action;
        InitializeComponent();
        var title = App.Text("Act_" + action.Key);
        Title = title;
        Accept.Content = title;
        Question.Text = string.Format(App.Text("Act_" + action.Key + "_Ask"), name, computer);
        Warning.Visibility = action.CutsOff(row) ? Visibility.Visible : Visibility.Collapsed;
        FrameworkElement first = Cancel;
        switch (action.Input)
        {
            case ActionInput.Account:
                AccountInput.Visibility = Visibility.Visible;
                first = Account;
                break;
            case ActionInput.Choice:
                Choice.Visibility = Visibility.Visible;
                Choice.ItemsSource = action.Choices(row);
                first = Choice;
                break;
            case ActionInput.Password:
                PasswordInput.Visibility = Visibility.Visible;
                first = First;
                break;
        }
        // Enter answers yes only where something was typed first.
        Accept.IsDefault = action.Input != ActionInput.None;
        Ready();
        Loaded += (_, _) => first.Focus();
        SourceInitialized += (_, _) => Ui.TitleBar(this);
    }

    internal string Entered => action.Input switch
    {
        ActionInput.Account => Account.Text.Trim(), ActionInput.Choice => Choice.SelectedItem as string ?? "", ActionInput.Password => First.Password, _ => ""
    };

    /// <returns>What was entered, empty when nothing had to be; null when the user has changed their mind.</returns>
    public static string? Ask(Window? owner, RowAction action, ListRow row, string name, string computer)
    {
        var window = new ActionWindow(action, row, name, computer) { Owner = owner };
        return window.ShowDialog() == true ? window.Entered : null;
    }

    private void Ready()
    {
        if (Accept is null) return;
        var differ = action.Input == ActionInput.Password && First.Password != Second.Password;
        Accept.IsEnabled = action.Input == ActionInput.None || Entered.Length > 0 && !differ;
        Problem.Text = differ && Second.Password.Length > 0 ? App.Text("PasswordsDiffer") : "";
    }

    private void AccountChanged(object sender, TextChangedEventArgs e) => Ready();
    private void ChoiceChanged(object sender, SelectionChangedEventArgs e) => Ready();
    private void PasswordChanged(object sender, RoutedEventArgs e) => Ready();
    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
