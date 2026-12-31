using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BerAdmin.Core;
using Microsoft.Win32;

namespace BerAdmin.Desktop.Views;

/// <summary>A key in the tree. Its children are read when it is opened; until then one empty child gives it its arrow.</summary>
internal sealed class RegistryNode : INotifyPropertyChanged
{
    private bool expanded;

    public RegistryNode(RegistryNode? parent, string path)
    {
        (Parent, Path, Name) = (parent, path, RegistryPath.Leaf(path));
        if (path.Length > 0) Children.Add(new(null, ""));
    }

    public RegistryNode? Parent { get; }
    public string Path { get; }
    public string Name { get; }
    public ObservableCollection<RegistryNode> Children { get; } = [];
    /// <summary>The children are the real ones.</summary>
    public bool IsRead { get; set; }
    public bool IsExpanded
    {
        get => expanded;
        set
        {
            if (expanded == value) return;
            expanded = value;
            PropertyChanged?.Invoke(this, new(nameof(IsExpanded)));
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Keeps the nodes that are still there, with everything that is open below them.</summary>
    public void Show(string[] names)
    {
        IsRead = true;
        var before = Children.Where(c => c.Path.Length > 0).ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        if (before.Count == names.Length && names.All(before.ContainsKey)) return;
        Children.Clear();
        foreach (var name in names) Children.Add(before.TryGetValue(name, out var old) ? old : new(this, RegistryPath.Join(Path, name)));
    }
}

internal sealed record RegistryRow(RegistryValue Value)
{
    public string Name => Value.Name.Length == 0 ? App.Text("RegistryDefault") : Value.Name;
    public string Type => RegistryValue.TypeName(Value.Type);
    // One line; the window for changing it shows it whole.
    public string Data => Value.Display.ReplaceLineEndings(" ") is var text && text.Length > 1000 ? text[..1000] + " …" : text;
}

internal sealed record RegistryHitRow(string Path, RegistryValue? Value)
{
    public string Name => Value is null ? "" : new RegistryRow(Value).Name;
    public string Data => Value is null ? "" : new RegistryRow(Value).Data;
}

/// <summary>
/// The registry of the connected computer, inside the app. BerAdmin opens it itself through Windows' own interface and with
/// the chosen account; Registry Editor and the policies about it play no part.
/// </summary>
public partial class RegistryPanel : UserControl, IToolPanel
{
    private const int MostHits = 1000;
    private readonly CancellationTokenSource gone = new();
    private readonly ObservableCollection<RegistryHitRow> hits = [];
    private IConnectedComputer? computer;
    private CancellationTokenSource? reading, finding;
    private bool serviceRuns, busy;
    private string path = "";

    /// <summary>Replaced in checks, where nobody answers a question.</summary>
    internal Func<string, string, bool> Confirm { get; set; }
    internal Func<string, RegistryValue?, RegistryValue?> AskValue { get; set; }

    public RegistryPanel()
    {
        InitializeComponent();
        Confirm = (title, message) => Ui.Confirm(Window.GetWindow(this), title, message);
        AskValue = (key, value) => ValueWindow.Ask(Window.GetWindow(this), key, value);
        Hits.ItemsSource = hits;
        App.LanguageChanged += Render;
    }

    internal string Path => path;
    internal IReadOnlyList<RegistryValue> Values { get; private set; } = [];
    internal IReadOnlyList<RegistryHitRow> Found => hits;
    private RegistryNode[] Roots => (RegistryNode[]?)Tree.ItemsSource ?? [];
    private RegistryNode? Node => Tree.SelectedItem as RegistryNode;
    private RegistryValue? Chosen => (Grid.SelectedItem as RegistryRow)?.Value;

    internal async Task OpenAsync(IConnectedComputer on)
    {
        computer = on;
        Tree.ItemsSource = RegistryPath.Roots.Select(r => new RegistryNode(null, r)).ToArray();
        await GoAsync(RegistryPath.Machine);
        // Its keys are there already, so the window begins with something to choose from.
        if (Roots.FirstOrDefault(r => r.Path == RegistryPath.Machine) is { IsRead: true } first) first.IsExpanded = true;
    }

    public bool Busy { get => busy; private set { busy = value; BusyChanged?.Invoke(); } }
    public event Action? BusyChanged;

    public void Stop()
    {
        App.LanguageChanged -= Render;
        gone.Cancel();
        reading?.Cancel();
        finding?.Cancel();
    }

    // ----- Reading.

    /// <summary>
    /// Asks the registry of the target. Its service is started before the first question and once more when it does not
    /// answer: Windows ends it after ten quiet minutes.
    /// </summary>
    private async Task<T> AskAsync<T>(Func<string?, T> work, CancellationToken cancellation)
    {
        var on = computer!;
        for (var again = false; ; again = true)
        {
            if (!serviceRuns && !on.IsHere)
            {
                State.Text = App.Text("RegistryStarting");
                var answer = await on.RunAsync(RemoteRegistry.Start, TimeSpan.FromMinutes(2), cancellation);
                if (answer.Exit != 0) throw new RemoteFailure("RegistryServiceFailed", answer.Exit ?? 0, answer.Text);
                serviceRuns = true;
            }
            try { return await on.NativeAsync(work, cancellation); }
            catch (RemoteFailure e) when (e.Key == "NativeNoAnswer" && !again && !on.IsHere) { serviceRuns = false; }
        }
    }

    /// <summary>Opens a key, with every key above it in the tree.</summary>
    /// <param name="value">The value to choose there.</param>
    internal async Task GoAsync(string to, string? value = null)
    {
        if (computer is null) return;
        reading?.Cancel();
        using var run = CancellationTokenSource.CreateLinkedTokenSource(gone.Token);
        reading = run;
        State.Text = App.Text("RegistryReading");
        try
        {
            var level = await AskAsync(server => RegistryWork.Level(server, to, run.Token), run.Token);
            if (reading != run) return;
            var way = await WayAsync(to, run.Token);
            if (reading != run || way is null) return;
            // A chosen key that is gone hands the choice to the one above it.
            moving = true;
            way[^1].Show(level.Keys);
            // The names as the registry has them, not as they were typed.
            path = way[^1].Path;
            Values = level.Values;
            Reveal(way);
            Render();
            if (value is not null && Grid.Items.OfType<RegistryRow>().FirstOrDefault(r => r.Value.Name.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } row)
            {
                Grid.SelectedItem = row;
                Grid.ScrollIntoView(row);
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        catch (Exception e) when (ConnectedComputerExtensions.IsExpected(e))
        {
            if (reading == run) State.Text = to + ": " + ConnectedComputerExtensions.Explain(e);
        }
        finally
        {
            if (reading == run) reading = null;
            Ready();
        }
    }

    /// <summary>The nodes from the root down to a key; those that were never opened are read on the way.</summary>
    private async Task<List<RegistryNode>?> WayAsync(string to, CancellationToken cancellation)
    {
        var parts = to.Split('\\');
        if (Roots.FirstOrDefault(r => r.Path.Equals(parts[0], StringComparison.OrdinalIgnoreCase)) is not { } at) return null;
        List<RegistryNode> way = [at];
        foreach (var part in parts.Skip(1))
        {
            RegistryNode? Below() => at.Children.FirstOrDefault(c => c.Path.Length > 0 && c.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
            if (Below() is null)
            {
                var from = at.Path;
                string[] names;
                try { names = (await AskAsync(server => RegistryWork.Level(server, from, cancellation), cancellation)).Keys; }
                // A key can be open to the account while the one above it is not.
                catch (RemoteFailure e) when (e.Key == "NativeDenied") { names = at.Children.Where(c => c.Path.Length > 0).Select(c => c.Name).Append(part).ToArray(); }
                at.Show(names);
            }
            // A link, or a key that was made a moment ago.
            if (Below() is null) at.Show(at.Children.Select(c => c.Name).Append(part).Order(StringComparer.OrdinalIgnoreCase).ToArray());
            way.Add(at = Below()!);
        }
        return way;
    }

    /// <summary>Opens the tree down to the last key and chooses it. Only what is on the screen exists there, so each level is brought in first.</summary>
    private void Reveal(List<RegistryNode> way)
    {
        moving = true;
        try
        {
            ItemsControl at = Tree;
            foreach (var node in way)
            {
                at.ApplyTemplate();
                at.UpdateLayout();
                if (at.ItemContainerGenerator.ContainerFromItem(node) is not TreeViewItem item)
                {
                    if (at.Items.IndexOf(node) is var index and >= 0 && Panel(at) is { } panel)
                    {
                        panel.BringIndexIntoViewPublic(index);
                        at.UpdateLayout();
                    }
                    if (at.ItemContainerGenerator.ContainerFromItem(node) is not TreeViewItem made) return;
                    item = made;
                }
                if (node == way[^1])
                {
                    item.IsSelected = true;
                    item.BringIntoView();
                    return;
                }
                node.IsExpanded = true;
                item.IsExpanded = true;
                at = item;
            }
        }
        finally { moving = false; }
    }
    /// <summary>The tree is being changed by the app and not by the user.</summary>
    private bool moving;

    private static VirtualizingPanel? Panel(DependencyObject under)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(under); i++)
        {
            var child = VisualTreeHelper.GetChild(under, i);
            if (child is VirtualizingPanel { IsItemsHost: true } panel) return panel;
            if (child is not TreeViewItem && Panel(child) is { } deeper) return deeper;
        }
        return null;
    }

    private async void KeyExpanded(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (moving || (e.OriginalSource as FrameworkElement)?.DataContext is not RegistryNode { IsRead: false, Path.Length: > 0 } node) return;
        try { node.Show((await AskAsync(server => RegistryWork.Level(server, node.Path, gone.Token), gone.Token)).Keys); }
        catch (OperationCanceledException) { }
        catch (Exception error) when (ConnectedComputerExtensions.IsExpected(error))
        {
            node.IsExpanded = false;
            State.Text = node.Path + ": " + ConnectedComputerExtensions.Explain(error);
        }
    }

    private async void KeyChosen(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!moving && Node is { Path.Length: > 0 } node && node.Path != path) await GoAsync(node.Path);
    }

    private void Render()
    {
        Address.Text = path;
        Ui.Fill(Grid, Values.Select(v => new RegistryRow(v)).ToArray());
        if (reading is null || Values.Count > 0 || path.Length > 0) State.Text = string.Format(App.Text("RegistryCount"), Node?.Children.Count(c => c.Path.Length > 0) ?? 0, Values.Count);
        Find.SetResourceReference(ContentControl.ContentProperty, finding is null ? "RegistryFind" : "Stop");
        Ready();
    }

    private void Ready()
    {
        var free = !busy && path.Length > 0;
        // The two roots hold keys only.
        var inside = free && RegistryPath.Parent(path) is not null;
        NewValue.IsEnabled = NewKey.IsEnabled = inside;
        Edit.IsEnabled = inside && Chosen is { } value && RegistryValue.Writable.Contains(value.Type);
        Rename.IsEnabled = inside && Chosen is { Name.Length: > 0 };
        Remove.IsEnabled = inside && Chosen is not null;
        RemoveKey.IsEnabled = RemoveKeyItem.IsEnabled = inside && !RegistryPath.IsVital(path);
        Export.IsEnabled = inside;
        Up.IsEnabled = inside;
        Find.IsEnabled = finding is not null || free && Wanted.Text.Trim().Length > 0;
    }

    // ----- Changing.

    /// <returns>Whether it was done.</returns>
    private async Task<bool> ChangeAsync(string key, string what, Action<string?> work, string? then = null, string? value = null)
    {
        if (computer is not { } on || busy) return false;
        Busy = true;
        Ready();
        string? problem = null;
        try { await AskAsync(server => { work(server); return true; }, gone.Token); }
        catch (OperationCanceledException) { return false; }
        catch (Exception e) when (ConnectedComputerExtensions.IsExpected(e)) { problem = ConnectedComputerExtensions.Explain(e); }
        finally { Busy = false; }
        var outcome = problem ?? App.Text("OutcomeDone");
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(App.Text("Tool_Registry") + ": " + App.Text(key), on), what, outcome, ""));
        if (problem is null) await GoAsync(then ?? path, value);
        Ready();
        State.Text = problem ?? App.Text(key) + ": " + outcome + " " + State.Text;
        return problem is null;
    }

    internal Task<bool> SetAsync(RegistryValue value) => path is var at && !Named(value.Name) ? Task.FromResult(false)
        : ChangeAsync("RegistryEdit", $"{at}\\{value.Name} = {RegistryValue.TypeName(value.Type)}: {new RegistryRow(value).Data}", server => RegistryWork.Set(server, at, value), value: value.Name);
    private static bool Named(string name) => name.Length <= 16383 && !name.Contains('\0');

    internal Task<bool> RemoveAsync(RegistryValue value)
    {
        var at = path;
        return !Confirm(App.Text("RegistryRemoveValue"), string.Format(App.Text("RegistryRemoveValueAsk"), new RegistryRow(value).Name, at, computer!.Snapshot.ComputerName)) ? Task.FromResult(false)
            : ChangeAsync("RegistryRemoveValue", $"{at}\\{value.Name} ({new RegistryRow(value).Data})", server => RegistryWork.Remove(server, at, value.Name));
    }

    internal Task<bool> RenameAsync(RegistryValue value, string name)
    {
        var at = path;
        return name == value.Name || name.Length == 0 || !Named(name) ? Task.FromResult(false)
            : ChangeAsync("FilesRename", $"{at}\\{value.Name} → {name}", server => RegistryWork.Rename(server, at, value, name), value: name);
    }

    internal Task<bool> CreateKeyAsync(string name)
    {
        if (!RegistryPath.IsKeyName(name)) { State.Text = App.Text("RegistryKeyNameInvalid"); return Task.FromResult(false); }
        var made = RegistryPath.Join(path, name);
        return ChangeAsync("RegistryNewKey", made, server => RegistryWork.CreateKey(server, made), made);
    }

    internal Task<bool> RemoveKeyAsync()
    {
        var at = path;
        if (RegistryPath.IsVital(at)) { State.Text = string.Format(App.Text("RegistryVital"), at); return Task.FromResult(false); }
        return !Confirm(App.Text("RegistryRemoveKey"), string.Format(App.Text("RegistryRemoveKeyAsk"), at, computer!.Snapshot.ComputerName)) ? Task.FromResult(false)
            : ChangeAsync("RegistryRemoveKey", at, server => RegistryWork.RemoveKey(server, at), RegistryPath.Parent(at));
    }

    /// <summary>Saves the key and everything below it as a .reg file on this computer.</summary>
    internal async Task<bool> ExportAsync(string file)
    {
        if (computer is not { } on || busy) return false;
        Busy = true;
        Ready();
        var at = path;
        string outcome;
        var done = false;
        var progress = new Progress<int>(count => { if (busy) State.Text = string.Format(App.Text("RegistryExporting"), count); });
        try
        {
            var (keys, closed) = await AskAsync(server => RegistryWork.Branch(server, at, progress, gone.Token), gone.Token);
            // Registry Editor writes and reads these files in UTF-16.
            await File.WriteAllTextAsync(file, RegistryPath.Export(keys), Encoding.Unicode, gone.Token);
            outcome = string.Format(App.Text(closed > 0 ? "RegistryExportedPart" : "RegistryExported"), keys.Count, file, closed);
            done = true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception e) when (ConnectedComputerExtensions.IsExpected(e) || e is UnauthorizedAccessException) { outcome = ConnectedComputerExtensions.Explain(e); }
        finally { Busy = false; }
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(App.Text("Tool_Registry") + ": " + App.Text("RegistryExport"), on), at + " → " + file, outcome, ""));
        Ready();
        State.Text = outcome;
        return done;
    }

    // ----- Searching.

    /// <summary>Looks through everything below the open key.</summary>
    internal async Task FindAsync(string text)
    {
        if (computer is null || text.Length == 0 || path.Length == 0) return;
        finding?.Cancel();
        using var run = CancellationTokenSource.CreateLinkedTokenSource(gone.Token);
        finding = run;
        hits.Clear();
        HitsRow.Height = new GridLength(1, GridUnitType.Star);
        Find.SetResourceReference(ContentControl.ContentProperty, "Stop");
        Ready();
        var from = path;
        HitsNote.Text = string.Format(App.Text("RegistryFinding"), 0, from);
        var progress = new Progress<string>(at => { if (finding == run) HitsNote.Text = string.Format(App.Text("RegistryFinding"), hits.Count, at); });
        // Collected in between, so that many hits at once do not hold up the window.
        var fresh = new List<RegistryHitRow>();
        void Take()
        {
            RegistryHitRow[] next;
            lock (fresh) { next = [.. fresh]; fresh.Clear(); }
            if (finding == run) foreach (var one in next) hits.Add(one);
        }
        using var most = CancellationTokenSource.CreateLinkedTokenSource(run.Token);
        var timer = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(300), System.Windows.Threading.DispatcherPriority.Background, (_, _) => Take(), Dispatcher);
        var count = 0;
        var end = "RegistryFound";
        try
        {
            await AskAsync(server =>
            {
                RegistryWork.Find(server, from, text, hit =>
                {
                    lock (fresh) fresh.Add(new(hit.Path, hit.Value));
                    if (++count >= MostHits) most.Cancel();
                }, progress, most.Token);
                return true;
            }, most.Token);
        }
        catch (OperationCanceledException) { end = count >= MostHits ? "RegistryFoundMost" : "RegistryFindStopped"; }
        catch (Exception e) when (ConnectedComputerExtensions.IsExpected(e)) { end = ConnectedComputerExtensions.Explain(e); }
        timer.Stop();
        Take();
        if (finding != run) return;
        finding = null;
        HitsNote.Text = string.Format(App.Text(end), hits.Count);
        Find.SetResourceReference(ContentControl.ContentProperty, "RegistryFind");
        Ready();
    }

    // ----- What the user presses.

    private async Task GoTypedAsync(string typed)
    {
        // Windows shows the branch of the user who asks under a name of its own; the registry holds it below Users.
        if (computer is { IsHere: true })
            foreach (var own in new[] { "HKCU", "HKEY_CURRENT_USER" })
                if (typed.Equals(own, StringComparison.OrdinalIgnoreCase) || typed.StartsWith(own + "\\", StringComparison.OrdinalIgnoreCase))
                { using var user = WindowsIdentity.GetCurrent(); typed = RegistryPath.Join(RegistryPath.Users, user.User!.Value) + typed[own.Length..]; break; }
        if (RegistryPath.Parse(typed) is { } to) await GoAsync(to);
        else State.Text = App.Text("RegistryAddressInvalid");
    }

    private async void AddressKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await GoTypedAsync(Address.Text.Trim());
    }

    private async void ReloadClick(object sender, RoutedEventArgs e) => await GoAsync(path.Length > 0 ? path : RegistryPath.Machine);
    private async void UpClick(object sender, RoutedEventArgs e) { if (RegistryPath.Parent(path) is { } above) await GoAsync(above); }
    private void ValueChosen(object sender, SelectionChangedEventArgs e) => Ready();
    private void WantedChanged(object sender, TextChangedEventArgs e) { if (Find is not null) Ready(); }
    private void KeyRightPressed(object sender, MouseButtonEventArgs e) { if (Ui.Above<TreeViewItem>(e.OriginalSource) is { } item) item.IsSelected = true; }
    private void ValueRightPressed(object sender, MouseButtonEventArgs e) { if (Ui.Above<DataGridRow>(e.OriginalSource) is { } row) Grid.SelectedItem = row.Item; }

    private async void ValueDoubleClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && Ui.Above<DataGridRow>(e.OriginalSource) is not null) await EditAsync();
    }

    private async void ValueKey(object sender, KeyEventArgs e)
    {
        if (Chosen is not { } value || e.Key is not (Key.Enter or Key.F2 or Key.Delete)) return;
        e.Handled = true;
        if (e.Key == Key.Enter) await EditAsync();
        else if (e.Key == Key.Delete) await RemoveAsync(value);
        else if (Rename.IsEnabled) RenameClick(sender, e);
    }

    private async Task EditAsync()
    {
        if (Chosen is not { } value) return;
        // What drivers keep is shown and left alone.
        if (!Edit.IsEnabled) ShowDetails(value);
        else if (AskValue(path, value) is { } changed) await SetAsync(changed);
    }

    private async void EditClick(object sender, RoutedEventArgs e) => await EditAsync();
    private async void NewValueClick(object sender, RoutedEventArgs e)
    {
        if (AskValue(path, null) is not { } value) return;
        if (Values.Any(v => v.Name.Equals(value.Name, StringComparison.OrdinalIgnoreCase))) State.Text = App.Text("RegistryValueExists");
        else await SetAsync(value);
    }

    private async void RenameClick(object sender, RoutedEventArgs e)
    {
        if (Chosen is { } value && PromptWindow.Ask(Window.GetWindow(this), App.Text("FilesRename"), App.Text("FileNameAsk"), value.Name, isName: n => n.Length > 0 && Named(n)) is { } name) await RenameAsync(value, name);
    }

    private async void RemoveClick(object sender, RoutedEventArgs e) { if (Chosen is { } value) await RemoveAsync(value); }

    private async void NewKeyClick(object sender, RoutedEventArgs e)
    {
        if (NewKey.IsEnabled && PromptWindow.Ask(Window.GetWindow(this), App.Text("RegistryNewKey"), App.Text("FileNameAsk"), "", isName: RegistryPath.IsKeyName) is { } name) await CreateKeyAsync(name);
    }

    private async void RemoveKeyClick(object sender, RoutedEventArgs e) => await RemoveKeyAsync();

    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        if (!Export.IsEnabled) return;
        var dialog = new SaveFileDialog { Filter = App.Text("RegistryFile") + "|*.reg", FileName = string.Join("_", RegistryPath.Leaf(path).Split(System.IO.Path.GetInvalidFileNameChars())) + ".reg" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await ExportAsync(dialog.FileName);
    }

    private void CopyPathClick(object sender, RoutedEventArgs e) => State.Text = App.Text(Ui.TryCopy(path) ? "Copied" : "CopyFailed");
    private void CopyValueClick(object sender, RoutedEventArgs e)
    {
        if (Chosen is { } value) State.Text = App.Text(Ui.TryCopy(string.Join('\t', path, value.Name, RegistryValue.TypeName(value.Type), value.Display)) ? "Copied" : "CopyFailed");
    }

    private void DetailsClick(object sender, RoutedEventArgs e) { if (Chosen is { } value) ShowDetails(value); }
    private void ShowDetails(RegistryValue value) => new DetailsWindow(new RegistryRow(value).Name, App.Text("Tool_Registry") + " · " + computer!.Snapshot.ComputerName,
    [
        new(App.Text("RegistryKey"), path), new(App.Text("ItemName"), value.Name), new(App.Text("FileKind"), RegistryValue.TypeName(value.Type)), new(App.Text("ItemValue"), value.Editable)
    ]) { Owner = Window.GetWindow(this) }.Show();

    private async void FindClick(object sender, RoutedEventArgs e)
    {
        if (finding is { } run) run.Cancel();
        else await FindAsync(Wanted.Text.Trim());
    }
    private async void WantedKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await FindAsync(Wanted.Text.Trim());
    }
    private async void HitDoubleClicked(object sender, MouseButtonEventArgs e)
    {
        if (Ui.Above<DataGridRow>(e.OriginalSource)?.Item is RegistryHitRow hit) await GoAsync(hit.Path, hit.Value?.Name);
    }
    private async void HitKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Hits.SelectedItem is not RegistryHitRow hit) return;
        e.Handled = true;
        await GoAsync(hit.Path, hit.Value?.Name);
    }
    private void CloseHitsClick(object sender, RoutedEventArgs e)
    {
        finding?.Cancel();
        HitsRow.Height = new GridLength(0);
        hits.Clear();
    }
}
