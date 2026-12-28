using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>The administrator accounts of this Windows user. A password can be replaced here but never read.</summary>
public partial class AccountsView : UserControl
{
    private AdminAccount? edited;
    private bool returning;

    /// <summary>The page was opened from the connection form; the account that was added, or null.</summary>
    public event Action<string?>? Returned;

    public AccountsView()
    {
        InitializeComponent();
        App.Accounts.Changed += Render;
        App.LanguageChanged += Render;
        Render();
    }

    /// <param name="returning">Go back to the connection form afterwards.</param>
    public void StartNew(bool returning = false)
    {
        this.returning = returning;
        Edit(null);
    }

    private void Edit(AdminAccount? account)
    {
        edited = account;
        EditorTitle.SetResourceReference(TextBlock.TextProperty, account is null ? "AccountNew" : "AccountEdit");
        (AccountName.Text, Domain.Text, User.Text) = (account?.Name ?? "", account?.Domain ?? "", account?.User ?? "");
        Password.Clear();
        KeepPassword.Visibility = account is null ? Visibility.Collapsed : Visibility.Visible;
        Problem.Visibility = Note.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Visible;
        Dispatcher.InvokeAsync(() => { Editor.BringIntoView(); AccountName.Focus(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Close()
    {
        Password.Clear();
        edited = null;
        Editor.Visibility = Visibility.Collapsed;
    }

    private void Render()
    {
        Cards.Children.Clear();
        if (App.Accounts.Unreadable) Say("AccountsUnreadable", bad: true);
        foreach (var account in App.Accounts.Accounts.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)) Cards.Children.Add(Card(account));
        if (Cards.Children.Count == 0) Cards.Children.Add(Ui.Text("AccountsEmpty", "Caption"));
    }

    private Border Card(AdminAccount account)
    {
        var row = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var edit = Ui.Button("AccountEditShort", (_, _) => { returning = false; Edit(account); });
        var remove = Ui.Button("AccountRemove", (_, _) => Remove(account));
        remove.Margin = new Thickness(0);
        AutomationProperties.SetHelpText(edit, account.Name);
        AutomationProperties.SetHelpText(remove, account.Name);
        actions.Children.Add(edit);
        actions.Children.Add(remove);
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = account.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var detail = new TextBlock { Text = account.Domain.Length > 0 || account.User.Contains('@') ? account.Display : account.User + "  ·  " + App.Text("AccountLocal") };
        detail.SetResourceReference(StyleProperty, "Caption");
        text.Children.Add(detail);
        row.Children.Add(text);
        var card = Ui.Panel(row);
        card.Padding = new Thickness(16, 12, 16, 12);
        card.Margin = new Thickness(0, 0, 0, 10);
        return card;
    }

    private void Say(string key, bool bad = false, string detail = "")
    {
        Note.Text = (App.Text(key) + " " + detail).Trim();
        Note.SetResourceReference(TextBlock.ForegroundProperty, bad ? "Bad" : "Text");
        Note.Visibility = Visibility.Visible;
    }

    private void Refuse(string text)
    {
        Problem.Text = text;
        Problem.Visibility = Visibility.Visible;
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (Editor.Visibility != Visibility.Visible) return;
        var name = AccountName.Text.Trim();
        try
        {
            if (App.Accounts.Save(edited, name, Domain.Text, User.Text, Password.Password) is { } problem) { Refuse(App.Text(problem)); return; }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Refuse(App.Text("AccountsNotSaved") + " " + error.Message);
            return;
        }
        Close();
        Say("AccountSaved");
        if (!returning) return;
        returning = false;
        Returned?.Invoke(name);
    }

    private void DiscardClick(object sender, RoutedEventArgs e)
    {
        if (Editor.Visibility != Visibility.Visible) return;
        Close();
        if (!returning) return;
        returning = false;
        Returned?.Invoke(null);
    }

    private void Remove(AdminAccount account)
    {
        if (!Ui.Confirm(Window.GetWindow(this), App.Text("AccountRemove"), string.Format(App.Text("AccountRemoveConfirm"), account.Name))) return;
        if (edited == account) Close();
        try { App.Accounts.Remove(account); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException) { Say("AccountsNotSaved", bad: true, error.Message); }
    }

    private void AddClick(object sender, RoutedEventArgs e) => StartNew();
}
