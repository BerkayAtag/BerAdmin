using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>One list from the connected computer, to search, sort and copy.</summary>
public partial class ListPanel : UserControl
{
    private IConnectedComputer? computer;
    private TargetList? list;
    private string tool = "";
    private Listing? listing;
    private CancellationTokenSource? active;
    public event Action? Closed;

    /// <summary>Which processes to end, asked with the chosen one and all of the same program. Replaced in checks, where nobody answers.</summary>
    internal Func<string, int, int[], string, int[]> AskEnd { get; set; }

    public ListPanel()
    {
        InitializeComponent();
        AskEnd = (name, id, same, on) => EndWindow.Ask(Window.GetWindow(this), name, id, same, on);
        App.LanguageChanged += Render;
    }

    private static CultureInfo Culture => CultureInfo.GetCultureInfo(App.English ? "en-US" : "tr-TR");
    private string Title => App.Text("Tool_" + tool);

    /// <param name="tool">The tool whose place the list takes, which is what the user clicked.</param>
    internal Task OpenAsync(IConnectedComputer computer, string tool, TargetList list)
    {
        (this.computer, this.tool, this.list, listing) = (computer, tool, list, null);
        Search.Text = "";
        Hidden.IsChecked = false;
        // Each list comes in an order of its own; the one chosen for the last list means nothing here.
        Grid.Items.SortDescriptions.Clear();
        var hidden = list == TargetLists.Applications ? "ShowHiddenApps" : list == TargetLists.ComputerPolicies || list == TargetLists.UserPolicies ? "ShowOverruled" : null;
        Hidden.Visibility = hidden is null ? Visibility.Collapsed : Visibility.Visible;
        if (hidden is not null) Hidden.SetResourceReference(ContentControl.ContentProperty, hidden);
        End.Visibility = EndItem.Visibility = list == TargetLists.Processes ? Visibility.Visible : Visibility.Collapsed;
        Render();
        return ReadAsync();
    }

    public void Stop()
    {
        active?.Cancel();
        active = null;
    }

    private async Task ReadAsync()
    {
        if (computer is not { } from || list is not { } wanted) return;
        Stop();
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

    private void BackClick(object sender, RoutedEventArgs e)
    {
        Stop();
        Closed?.Invoke();
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        // Tabs between the columns, so the list lands in Excel as a table. In the order on the screen.
        if (list is null) return;
        var columns = list.Columns.Select((column, i) => (column, i)).Where(c => !c.column.Detail).ToArray();
        var rows = Grid.Items.OfType<ListRow>().Select(row => columns.Select(c => Convert.ToString(row[c.i], Culture) ?? "").ToArray());
        SayCopied(Ui.TryCopy(string.Join(Environment.NewLine, rows.Prepend(columns.Select(c => App.Text(c.column.Key)).ToArray())
            .Select(row => string.Join('\t', row.Select(cell => cell.ReplaceLineEndings(" ").Replace('\t', ' ')))))));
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
