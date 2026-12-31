using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>One list from the connected computer, to search, sort and copy, with what can be done with its rows.</summary>
public partial class ListPanel : UserControl, IToolPanel
{
    private IConnectedComputer? computer;
    private TargetList? list;
    private string name = "";
    private Listing? listing;
    private CancellationTokenSource? active;
    private bool acting;
    /// <summary>The buttons and menu entries that depend on the chosen row.</summary>
    private readonly List<(FrameworkElement Control, RowAction[] Actions)> choices = [];

    /// <summary>Which processes to end, asked with the chosen one and all of the same program. Replaced in checks, where nobody answers.</summary>
    internal Func<string, int, int[], string, int[]> AskEnd { get; set; }
    /// <summary>Asks whether an action may go on and for what it needs. Null when the user has changed their mind.</summary>
    internal Func<RowAction, ListRow, string, string, string?> AskAction { get; set; }

    public ListPanel()
    {
        InitializeComponent();
        AskEnd = (name, id, same, on) => EndWindow.Ask(Window.GetWindow(this), name, id, same, on);
        AskAction = (action, row, name, on) => ActionWindow.Ask(Window.GetWindow(this), action, row, name, on);
        App.LanguageChanged += Render;
    }

    private static CultureInfo Culture => CultureInfo.GetCultureInfo(App.English ? "en-US" : "tr-TR");
    private string Title => App.Text(name);
    internal Listing? Read => listing;

    /// <param name="name">The key of the heading, which is what the user clicked.</param>
    internal Task OpenAsync(IConnectedComputer computer, string name, TargetList list)
    {
        (this.computer, this.name, this.list, listing) = (computer, name, list, null);
        var hidden = list == TargetLists.Applications ? "ShowHiddenApps" : list == TargetLists.ComputerPolicies || list == TargetLists.UserPolicies ? "ShowOverruled" : null;
        Hidden.Visibility = hidden is null ? Visibility.Collapsed : Visibility.Visible;
        if (hidden is not null) Hidden.SetResourceReference(ContentControl.ContentProperty, hidden);
        End.Visibility = EndItem.Visibility = list == TargetLists.Processes ? Visibility.Visible : Visibility.Collapsed;
        if (Actions.Children.Count == 0) Offer(RowActions.For(list));
        Render();
        return ReadAsync();
    }

    /// <summary>Reading a list can be cut short, doing something should not be.</summary>
    public bool Busy { get => acting; private set { acting = value; BusyChanged?.Invoke(); } }
    public event Action? BusyChanged;

    public void Stop()
    {
        App.LanguageChanged -= Render;
        Halt();
    }

    private void Halt()
    {
        active?.Cancel();
        active = null;
    }

    /// <summary>A button and a menu entry for each action; those of one group share a button that opens a menu.</summary>
    private void Offer(IReadOnlyList<RowAction> actions)
    {
        if (actions.Count == 0) return;
        Actions.Visibility = Visibility.Visible;
        if (actions.Any(a => !a.ForAll)) Menu.Items.Add(new Separator());
        foreach (var group in actions.GroupBy(a => a.Group ?? a.Key))
        {
            var all = group.ToArray();
            var button = Ui.Button("Act_" + group.Key, (sender, _) => Press((Button)sender, all));
            button.Margin = new Thickness(0, 0, 8, 6);
            button.Padding = new Thickness(12, 6, 12, 6);
            System.Windows.Automation.AutomationProperties.SetAutomationId(button, "Act_" + group.Key);
            Actions.Children.Add(button);
            choices.Add((button, all));
            if (all[0].ForAll) continue;
            var entry = Entry(group.Key, all);
            if (all[0].Group is not null) foreach (var one in all) entry.Items.Add(Entry(one.Key, [one]));
            Menu.Items.Add(entry);
        }
    }

    private MenuItem Entry(string key, RowAction[] actions)
    {
        var entry = new MenuItem();
        entry.SetResourceReference(HeaderedItemsControl.HeaderProperty, "Act_" + key);
        if (key == actions[0].Key) entry.Click += async (_, _) => await ActAsync(actions[0]);
        choices.Add((entry, actions));
        return entry;
    }

    private async void Press(Button button, RowAction[] actions)
    {
        if (actions[0].Group is null) { await ActAsync(actions[0]); return; }
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        foreach (var action in actions)
        {
            var entry = new MenuItem { IsEnabled = Fits(action) };
            entry.SetResourceReference(HeaderedItemsControl.HeaderProperty, "Act_" + action.Key);
            entry.Click += async (_, _) => await ActAsync(action);
            menu.Items.Add(entry);
        }
        menu.IsOpen = true;
    }

    private bool Fits(RowAction action) => active is null && listing is not null && (action.ForAll || Grid.SelectedItem is ListRow row && action.Fits(row));

    private async Task ReadAsync()
    {
        if (computer is not { } from || list is not { } wanted) return;
        var chosen = Grid.SelectedItem as ListRow;
        Halt();
        using var run = new CancellationTokenSource();
        active = run;
        Reload.IsEnabled = Copy.IsEnabled = false;
        Choosable();
        // Group Policy works out its report anew each time, which takes longer than reading a list.
        State.Text = App.Text(wanted.Body.Contains("gpresult") ? "PoliciesReading" : "ListReading");
        string outcome;
        try
        {
            var read = await from.ReadAsync(wanted, run.Token);
            if (active != run) return;
            listing = read;
            Render();
            // The same entry stays chosen, whatever has become of it.
            if (chosen is not null && Grid.Items.OfType<ListRow>().FirstOrDefault(r => Identity(wanted, r) == Identity(wanted, chosen)) is { } again)
            {
                Grid.SelectedItem = again;
                Grid.ScrollIntoView(again);
            }
            outcome = State.Text;
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { return; }
        catch (Exception e) when (e is RemoteFailure or InventoryNameException or TimeoutException or FormatException or IOException)
        {
            if (active != run) return;
            State.Text = outcome = ConnectedComputerExtensions.Explain(e);
        }
        finally
        {
            if (active == run)
            {
                active = null;
                Reload.IsEnabled = true;
                Copy.IsEnabled = listing is not null;
                Choosable();
            }
        }
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(Title, from), "", outcome, ""));
    }

    private static string Identity(TargetList list, ListRow row) => string.Join('\n', list.Columns.Zip(row.Cells)
        .Where(c => c.First.Key is "ItemName" or "ProcessId" or "DeviceId" or "TaskPath" or "SecurityId" or "SessionNumber" or "FileNumber" or "Thumbprint" or "RecordId" or "PolicyObjectId" or "RegistryKey" or "PolicyKey")
        .Select(c => c.Second));

    private void Render()
    {
        if (list is null) return;
        Heading.Text = Title;
        Copy.SetResourceReference(ContentControl.ContentProperty, "CopyList");
        Grid.Columns.Clear();
        for (var i = 0; i < list.Columns.Length; i++)
        {
            var column = list.Columns[i];
            if (column.Detail) continue;
            Grid.Columns.Add(new DataGridTextColumn
            {
                Header = App.Text(column.Key), Width = new DataGridLength(column.Width), SortMemberPath = $"Sort[{i}]",
                Binding = new Binding($"[{i}]") { ConverterCulture = Culture, StringFormat = Format(column) },
                // A value of several lines is cut to its first; the details show it whole.
                ElementStyle = Line
            });
        }
        Filter();
    }

    private static string? Format(ListColumn column) => !column.Number ? null : column.Id ? "0" : "#,0.##";
    private static string Text(ListColumn column, object? cell) => cell is decimal number ? number.ToString(Format(column), Culture) : Convert.ToString(cell, Culture) ?? "";

    private static readonly Style Line = new(typeof(TextBlock))
    {
        Setters = { new Setter(TextBlock.TextWrappingProperty, TextWrapping.NoWrap), new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis), new Setter(MarginProperty, new Thickness(2, 0, 2, 0)) }
    };

    private ListRow[] Shown => listing?.Rows.Where(r => TargetList.Matches(r, Search.Text, Hidden.IsChecked == true, Culture)).ToArray() ?? [];

    private void Filter()
    {
        var shown = Shown;
        Ui.Fill(Grid, shown);
        if (listing is { Rows.Length: 0, Empty: { } why }) State.Text = (App.Text(why) + " " + listing.Said).Trim();
        else if (listing is not null) State.Text = string.Format(App.Text("ListCount"), listing.Machine, shown.Length, listing.Rows.Length) +
            (list == TargetLists.Processes && computer is { NeedsSystem: true } ? " " + App.Text("AsSystem") : "");
        else if (active is null) State.Text = "";
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => Filter();
    private void HiddenChanged(object sender, RoutedEventArgs e) => Filter();
    private void RowChanged(object sender, SelectionChangedEventArgs e) => Choosable();
    /// <summary>What can be done with the chosen row; ending a process waits for a reading that is under way.</summary>
    private void Choosable()
    {
        Open.IsEnabled = Grid.SelectedItem is ListRow;
        End.IsEnabled = EndItem.IsEnabled = active is null && Open.IsEnabled;
        foreach (var (control, actions) in choices) control.IsEnabled = actions.Any(Fits);
    }

    private void OpenClick(object sender, RoutedEventArgs e) => ShowDetails();
    // A double click on a heading or scroll bar opens nothing.
    private void RowDoubleClicked(object sender, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left && Ui.Above<DataGridRow>(e.OriginalSource) is not null) ShowDetails(); }
    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (Grid.SelectedItem is not ListRow || e.Key is not (Key.Enter or Key.Delete) || e.Key == Key.Delete && !End.IsVisible) return;
        e.Handled = true;
        if (e.Key == Key.Enter) ShowDetails();
        else EndClick(sender, e);
    }

    /// <summary>The menu works on the row and cell under the pointer, not on the ones chosen before.</summary>
    private void RightPressed(object sender, MouseButtonEventArgs e)
    {
        if (Ui.Above<DataGridCell>(e.OriginalSource) is { DataContext: ListRow row } cell) Grid.CurrentCell = new(Grid.SelectedItem = row, cell.Column);
    }

    /// <summary>Everything about the chosen row in a window of its own, to select and copy from.</summary>
    /// <returns>Null when no row is chosen.</returns>
    internal DetailsWindow? ShowDetails()
    {
        if (list is null || listing is null || computer is null || Grid.SelectedItem is not ListRow row) return null;
        // A list of names and values is one thing as a whole.
        var details = list.IsSheet ? listing.Rows.Select(r => new Detail(Text(list.Columns[0], r[0]), Text(list.Columns[1], r[1])))
            : list.Columns.Select((column, i) => (column, Value: Text(column, row[i]))).Where(c => !c.column.Detail || c.Value.Length > 0).Select(c => new Detail(App.Text(c.column.Key), c.Value));
        var heading = list.IsSheet ? listing.Machine : Text(list.Columns[0], row[0]) is { Length: > 0 } name ? name : Title;
        var window = new DetailsWindow(heading, Title + " · " + listing.Machine, details.ToArray()) { Owner = Window.GetWindow(this) };
        window.Show();
        return window;
    }

    private void CopyCellClick(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not ListRow row || list is null || Grid.CurrentCell.Column is not { } column) return;
        var at = Array.FindIndex(list.Columns, c => App.Text(c.Key) == (string)column.Header);
        if (at >= 0) SayCopied(Ui.TryCopy(Text(list.Columns[at], row[at])));
    }

    private void CopyRowClick(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is ListRow row && list is not null)
            SayCopied(Ui.TryCopy(string.Join(Environment.NewLine, list.Columns.Select((c, i) => App.Text(c.Key) + "\t" + Text(c, row[i])))));
    }

    private void SayCopied(bool copied) => Copy.SetResourceReference(ContentControl.ContentProperty, copied ? "Copied" : "CopyFailed");
    private async void ReloadClick(object sender, RoutedEventArgs e) => await ReadAsync();

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        // Tabs between the columns, so the list lands in Excel as a table. In the order on the screen.
        if (list is null) return;
        var columns = list.Columns.Select((column, i) => (column, i)).Where(c => !c.column.Detail).ToArray();
        var rows = Grid.Items.OfType<ListRow>().Select(row => columns.Select(c => Convert.ToString(row[c.i], Culture) ?? "").ToArray());
        SayCopied(Ui.TryCopy(string.Join(Environment.NewLine, rows.Prepend(columns.Select(c => App.Text(c.column.Key)).ToArray())
            .Select(row => string.Join('\t', row.Select(cell => cell.ReplaceLineEndings(" ").Replace('\t', ' ')))))));
    }

    /// <summary>Does something with the chosen row, or with the computer as a whole, and reads the list again.</summary>
    internal async Task ActAsync(RowAction action)
    {
        if (computer is not { } from || list is not { } of || !Fits(action)) return;
        var row = action.ForAll ? new([]) : (ListRow)Grid.SelectedItem;
        var what = action.ForAll ? from.Snapshot.ComputerName : Text(of.Columns[0], row[0]) is { Length: > 0 } first ? first : Text(of.Columns[1], row[1]);
        var entered = "";
        if (action.Asks || action.Input != ActionInput.None)
        {
            if (AskAction(action, row, what, from.Snapshot.ComputerName) is not { } answer) return;
            entered = answer;
        }
        using var run = new CancellationTokenSource();
        active = run;
        Busy = true;
        Reload.IsEnabled = false;
        Choosable();
        State.Text = App.Text("OutcomeRunning");
        string? problem = null;
        try
        {
            if (action.Input == ActionInput.Password)
            {
                var user = Text(of.Columns.First(c => c.Key == "ItemName"), row[Array.FindIndex(of.Columns, c => c.Key == "ItemName")]);
                await from.NativeAsync(server => { Native.SetPassword(server, user, entered); return true; }, run.Token);
            }
            else
            {
                var answer = await from.RunAsync(action.Script(row, entered), TimeSpan.FromMinutes(5), run.Token);
                if (answer.Exit != 0) problem = action.Refusal != 0 && answer.Exit == action.Refusal ? App.Text("Act_" + action.Key + "_Refused") : string.Format(App.Text("ActionFailed"), answer.Exit, answer.Text);
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { return; }
        catch (Exception error) when (ConnectedComputerExtensions.IsExpected(error)) { problem = ConnectedComputerExtensions.Explain(error); }
        finally
        {
            Busy = false;
            if (active == run)
            {
                active = null;
                Reload.IsEnabled = true;
                Choosable();
            }
        }
        var outcome = problem ?? App.Text("Act_" + action.Key) + ": " + App.Text("OutcomeDone");
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(App.Text("Act_" + action.Key), from),
            what + (action.Input is ActionInput.Account or ActionInput.Choice ? ": " + entered : ""), outcome, ""));
        if (problem is null) await ReadAsync();
        if (active is null) State.Text = problem ?? outcome + " " + State.Text;
    }

    private async void EndClick(object sender, RoutedEventArgs e) => await EndAsync();

    /// <summary>Ends the chosen process, or the whole program it belongs to.</summary>
    internal async Task EndAsync()
    {
        if (computer is not { } from || active is not null || listing is null || Grid.SelectedItem is not ListRow { Cells: [string name, decimal number, ..] } row) return;
        if (TargetLists.IsCritical(name)) { State.Text = string.Format(App.Text("EndCritical"), name); return; }
        var ids = AskEnd(name, (int)number, TargetLists.SameProgram(listing.Rows, row), from.Snapshot.ComputerName);
        if (ids.Length == 0) return;
        using var run = new CancellationTokenSource();
        active = run;
        Busy = true;
        Reload.IsEnabled = false;
        Choosable();
        State.Text = App.Text("OutcomeRunning");
        string? problem;
        try { problem = await from.EndAsync(ids, name, run.Token); }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { return; }
        catch (Exception error) when (error is RemoteFailure or InventoryNameException or TimeoutException or IOException)
        {
            problem = ConnectedComputerExtensions.Explain(error);
        }
        finally
        {
            Busy = false;
            if (active == run)
            {
                active = null;
                Reload.IsEnabled = true;
                Choosable();
            }
        }
        var outcome = problem ?? string.Format(App.Text("EndDone"), name, ids.Length);
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(App.Text("EndProcess"), from), $"{name} ({string.Join(", ", ids)})", outcome, ""));
        if (problem is null) await ReadAsync();
        if (computer == from && active is null) State.Text = problem ?? outcome + " " + State.Text;
    }
}
