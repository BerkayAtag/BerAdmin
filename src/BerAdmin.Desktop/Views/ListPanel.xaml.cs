using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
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

    public ListPanel()
    {
        InitializeComponent();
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
        Hidden.Visibility = list == TargetLists.Applications ? Visibility.Visible : Visibility.Collapsed;
        End.Visibility = list == TargetLists.Processes ? Visibility.Visible : Visibility.Collapsed;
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
        Reload.IsEnabled = Copy.IsEnabled = End.IsEnabled = false;
        State.Text = App.Text("ListReading");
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
            Grid.Columns.Add(new DataGridTextColumn
            {
                Header = App.Text(column.Key), Width = new DataGridLength(column.Width), SortMemberPath = $"[{i}]",
                Binding = new Binding($"[{i}]") { ConverterCulture = Culture, StringFormat = !column.Number ? null : column.Id ? "0" : "#,0.##" }
            });
        }
        Filter();
    }

    private ListRow[] Shown => listing?.Rows.Where(r => TargetList.Matches(r, Search.Text, Hidden.IsChecked == true, Culture)).ToArray() ?? [];

    private void Filter()
    {
        var shown = Shown;
        // Keeps the order the user chose by clicking a heading.
        var sorting = Grid.Items.SortDescriptions.ToArray();
        Grid.ItemsSource = shown;
        foreach (var sort in sorting) Grid.Items.SortDescriptions.Add(sort);
        if (listing is not null) State.Text = string.Format(App.Text("ListCount"), listing.Machine, shown.Length, listing.Rows.Length);
        else if (active is null) State.Text = "";
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => Filter();
    private void HiddenChanged(object sender, RoutedEventArgs e) => Filter();
    private void RowChanged(object sender, SelectionChangedEventArgs e) => End.IsEnabled = active is null && Grid.SelectedItem is ListRow;
    private async void ReloadClick(object sender, RoutedEventArgs e) => await ReadAsync();

    private void BackClick(object sender, RoutedEventArgs e)
    {
        Stop();
        Closed?.Invoke();
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        // Tabs between the columns, so the list lands in Excel as a table. In the order on the screen.
        var rows = Grid.Items.OfType<ListRow>().Select(row => row.Cells.Select(cell => Convert.ToString(cell, Culture) ?? "").ToArray());
        Copy.SetResourceReference(ContentControl.ContentProperty, Ui.TryCopy(string.Join(Environment.NewLine,
            rows.Prepend(Grid.Columns.Select(c => (string)c.Header).ToArray())
                .Select(row => string.Join('\t', row.Select(cell => cell.ReplaceLineEndings(" ").Replace('\t', ' ')))))) ? "Copied" : "CopyFailed");
    }

    private async void EndClick(object sender, RoutedEventArgs e)
    {
        if (computer is not { } from || active is not null || Grid.SelectedItem is not ListRow { Cells: [string name, decimal id, ..] }) return;
        if (!Ui.Confirm(Window.GetWindow(this), App.Text("EndProcess"), string.Format(App.Text("EndProcessConfirm"), name, id, from.Snapshot.ComputerName))) return;
        using var run = new CancellationTokenSource();
        active = run;
        Reload.IsEnabled = End.IsEnabled = false;
        State.Text = App.Text("OutcomeRunning");
        string? problem = null;
        try
        {
            var answer = await from.RunAsync(TargetLists.EndProcess((int)id, name), TimeSpan.FromMinutes(1), run.Token);
            if (answer.Exit != 0) problem = answer.Text;
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { return; }
        catch (Exception error) when (error is RemoteFailure or InventoryNameException or TimeoutException or IOException)
        {
            problem = ConnectedComputerExtensions.Explain(error);
        }
        finally
        {
            if (active == run) { active = null; Reload.IsEnabled = true; }
        }
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(App.Text("EndProcess"), from), $"{name} ({id})", problem ?? App.Text("OutcomeDone"), ""));
        if (problem is null) await ReadAsync();
        else State.Text = problem;
    }
}
