using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BerAdmin.Core;
using Microsoft.Win32;

namespace BerAdmin.Desktop.Views;

/// <summary>One line of the page.</summary>
internal sealed record FileRow(FileEntry Entry, CultureInfo Culture)
{
    public string Name => Entry.Name;
    public string Order => (Entry.IsFolder ? "0" : "1") + Entry.Name;
    public DateTime ModifiedAt => Entry.Modified;
    // A drive without dates answers with the year 1601.
    public string Modified => Entry.Modified.Year < 1980 ? "" : Entry.Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    public long Bytes => Entry.Size ?? -1;
    public string Size => Entry.Size is { } size ? Ui.Bytes(size, Culture) : "";
    public string Kind => (Entry.Attributes & FileAttributes.ReparsePoint) != 0 ? App.Text("FileLink") : Entry.IsFolder ? App.Text("FileFolder")
        : Path.GetExtension(Entry.Name) is { Length: > 1 } ending ? ending[1..].ToUpperInvariant() : App.Text("FilePlain");
    public string Icon => (Entry.Attributes & FileAttributes.ReparsePoint) != 0 ? "\uE71B" : Entry.IsFolder ? "\uE8B7" : "\uE8A5";
    public double Strength => (Entry.Attributes & FileAttributes.Hidden) != 0 ? 0.6 : 1;
}

/// <summary>
/// The drives of the connected computer, inside the app. The administrative shares are opened by BerAdmin itself with the
/// chosen account, so neither File Explorer nor a question for a password appears.
/// </summary>
public partial class FilesPanel : UserControl
{
    /// <summary>Copies that were opened from the target wait here until the app closes.</summary>
    private static readonly string Opened = Path.Combine(Path.GetTempPath(), "BerAdmin-files");
    /// <summary>These run or change something when they are opened, whatever Windows thinks of them.</summary>
    private static readonly string[] Programs = [".exe", ".com", ".scr", ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".msi", ".msp", ".msc", ".cpl", ".reg", ".lnk", ".url", ".jar", ".py", ".dll", ".inf", ".chm"];

    private IConnectedComputer? computer;
    private string place = @"C:\";
    private FileEntry[]? entries;
    private CancellationTokenSource? reading, working;
    public event Action? Closed;

    /// <summary>Replaced in checks, where nobody answers a question.</summary>
    internal Func<string, string, bool> Confirm { get; set; }
    internal Action<string> OpenFile { get; set; } = path => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();

    public FilesPanel()
    {
        InitializeComponent();
        Confirm = (title, message) => Ui.Confirm(Window.GetWindow(this), title, message);
        App.LanguageChanged += Render;
    }

    private static CultureInfo Culture => CultureInfo.GetCultureInfo(App.English ? "en-US" : "tr-TR");
    internal string Place => place;
    private FileEntry[] Chosen => Grid.SelectedItems.OfType<FileRow>().Select(r => r.Entry).ToArray();

    internal Task OpenAsync(IConnectedComputer next)
    {
        // Coming back to the page shows the folder that was open, or the copy that is still running.
        if (next == computer && (working is not null || entries is not null)) return working is null ? GoAsync(place) : Task.CompletedTask;
        Stop();
        (computer, entries) = (next, null);
        Search.Text = "";
        Protected.IsChecked = false;
        Drives.Children.Clear();
        foreach (var disk in next.Snapshot.Disks)
        {
            var name = disk.Name;
            var chip = new RadioButton { Content = name, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Tag = name[..1] };
            chip.SetResourceReference(StyleProperty, "Chip");
            chip.Click += async (_, _) => await GoAsync(name[..1] + @":\");
            Drives.Children.Add(chip);
        }
        Render();
        return GoAsync(next.Snapshot.Disks.Any(d => d.Name.StartsWith('C')) || next.Snapshot.Disks.Length == 0 ? @"C:\" : next.Snapshot.Disks[0].Name[..1] + @":\");
    }

    /// <summary>Ends reading and copying: the connection is going.</summary>
    public void Stop()
    {
        reading?.Cancel();
        working?.Cancel();
        (reading, working) = (null, null);
        computer = null;
        entries = null;
    }

    /// <summary>Removes the copies that were opened. One that is still open in a program stays until the next time.</summary>
    internal static void Forget()
    {
        try { if (Directory.Exists(Opened)) FileWork.Delete(Opened, CancellationToken.None); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Still in use. */ }
    }

    // ----- Reading.

    internal async Task GoAsync(string to, string? select = null)
    {
        if (computer is not { } from || working is not null) return;
        reading?.Cancel();
        using var run = new CancellationTokenSource();
        reading = run;
        State.Text = App.Text("FilesReading");
        var share = from.Share(to);
        try
        {
            var read = await from.FilesAsync(() => FileWork.List(share), run.Token);
            if (reading != run) return;
            (place, entries, reading) = (to, read, null);
            Address.Text = place;
            Search.Text = "";
            Render();
            var row = select is null ? null : Grid.Items.OfType<FileRow>().FirstOrDefault(r => r.Name.Equals(select, StringComparison.OrdinalIgnoreCase));
            if (row is not null) { Grid.SelectedItem = row; Grid.ScrollIntoView(row); }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { return; }
        // The address of a file leads to its folder.
        catch (RemoteFailure e) when (e.Code == 267 && RemotePath.Parent(to) is { } folder && reading == run) { reading = null; await GoAsync(folder, to[(to.LastIndexOf('\\') + 1)..]); }
        catch (Exception e) when (e is RemoteFailure or InventoryNameException or TimeoutException)
        {
            if (reading != run) return;
            reading = null;
            Render();
            State.Text = to + ": " + ConnectedComputerExtensions.Explain(e);
        }
    }

    private void Render()
    {
        foreach (var chip in Drives.Children.OfType<RadioButton>()) chip.IsChecked = (string)chip.Tag == place[..1];
        var words = Search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shown = (entries ?? []).Where(e => (Protected.IsChecked == true || !e.IsProtected) &&
            words.All(w => Culture.CompareInfo.IndexOf(e.Name, w, CompareOptions.IgnoreCase) >= 0)).Select(e => new FileRow(e, Culture)).ToArray();
        var sorting = Grid.Items.SortDescriptions.ToArray();
        Grid.ItemsSource = shown;
        foreach (var sort in sorting) Grid.Items.SortDescriptions.Add(sort);
        if (entries is not null && working is null)
            State.Text = string.Format(Culture, App.Text("FilesCount"), shown.Count(r => r.Entry.IsFolder), shown.Count(r => !r.Entry.IsFolder), Ui.Bytes(shown.Sum(r => (double)(r.Entry.Size ?? 0)), Culture));
        Ready();
    }

    private void Ready()
    {
        var free = working is null && entries is not null;
        var chosen = Chosen;
        Send.IsEnabled = SendFolder.IsEnabled = Create.IsEnabled = free;
        Save.IsEnabled = Remove.IsEnabled = free && chosen.Length > 0;
        Rename.IsEnabled = free && chosen.Length == 1;
        Reload.IsEnabled = Address.IsEnabled = Drives.IsEnabled = Grid.IsEnabled = working is null;
        Up.IsEnabled = working is null && !RemotePath.IsRoot(place);
        Halt.Visibility = Progress.Visibility = working is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ----- Changing.

    /// <param name="work">Gets the way to act as the chosen account, and says how to describe the result.</param>
    /// <returns>False when it did not get to its end.</returns>
    private async Task<bool> WorkAsync(string key, string what, Func<Action<Action>, IProgress<CopyProgress>, CancellationToken, string> work, string? select = null, bool changes = true)
    {
        if (computer is not { } on || working is not null) return false;
        reading?.Cancel();
        reading = null;
        using var run = new CancellationTokenSource();
        working = run;
        Progress.Value = 0;
        State.Text = App.Text("OutcomeRunning");
        Ready();
        var progress = new Progress<CopyProgress>(p =>
        {
            if (working != run || p.Name.Length == 0) return;
            Progress.Value = p.Percent;
            State.Text = string.Format(Culture, App.Text("FilesCopying"), p.Name, Math.Min(p.Files + 1, p.AllFiles), p.AllFiles, Ui.Bytes(p.Bytes, Culture), Ui.Bytes(p.AllBytes, Culture));
        });
        string outcome;
        var done = false;
        try
        {
            outcome = await on.FilesAsync(there => work(there, progress, run.Token), run.Token);
            done = true;
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { outcome = App.Text("OutcomeCanceled"); }
        catch (Exception e) when (e is RemoteFailure or InventoryNameException or TimeoutException) { outcome = ConnectedComputerExtensions.Explain(e); }
        var here = working == run;
        if (here) working = null;
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(App.Text("Tool_Files") + ": " + App.Text(key), on), what, outcome, ""));
        // The connection has gone meanwhile, and the page with it.
        if (!here) return done;
        // Part of the work may be done even when it did not finish.
        if (changes) await GoAsync(place, select);
        Ready();
        State.Text = outcome;
        return done;
    }

    private string Spell(IEnumerable<string> names)
    {
        var all = names.ToArray();
        return string.Join(Environment.NewLine, all.Take(8).Select(n => "• " + n)) + (all.Length > 8 ? Environment.NewLine + "• … (" + all.Length + ")" : "");
    }

    /// <summary>From the target to a folder of this computer.</summary>
    internal async Task<bool> SaveAsync(IReadOnlyList<FileEntry> items, string folder)
    {
        if (computer is not { } on || items.Count == 0) return false;
        var sources = items.Select(i => on.Share(RemotePath.Join(place, i.Name))).ToArray();
        var taken = FileWork.Taken(sources, folder);
        if (taken.Length > 0 && !Confirm(App.Text("FilesSave"), string.Format(App.Text("FilesReplace"), folder, Spell(taken)))) return false;
        return await WorkAsync("FilesSave", string.Join(", ", items.Select(i => RemotePath.Join(place, i.Name))) + " → " + folder,
            (there, progress, cancellation) => string.Format(App.Text("FilesSaved"), FileWork.Copy(sources, folder, progress, cancellation, here: there), folder), changes: false);
    }

    /// <summary>From this computer into the folder that is open.</summary>
    internal async Task<bool> SendAsync(IReadOnlyList<string> paths)
    {
        if (computer is not { } on || paths.Count == 0 || entries is not { } inside) return false;
        // The root of a drive has no name of its own.
        if (paths.Any(p => string.IsNullOrEmpty(Path.GetFileName(p)))) { State.Text = App.Text("FileNameInvalid"); return false; }
        var taken = paths.Select(p => Path.GetFileName(p)!).Where(n => inside.Any(e => e.Name.Equals(n, StringComparison.OrdinalIgnoreCase))).ToArray();
        var folder = place;
        if (taken.Length > 0 && !Confirm(App.Text("FilesSend"), string.Format(App.Text("FilesReplace"), folder, Spell(taken)))) return false;
        var share = on.Share(folder);
        return await WorkAsync("FilesSend", string.Join(", ", paths) + " → " + folder,
            (there, progress, cancellation) => string.Format(App.Text("FilesSent"), FileWork.Copy(paths, share, progress, cancellation, there: there), folder), Path.GetFileName(paths[0]));
    }

    internal async Task<bool> CreateAsync(string name)
    {
        if (computer is not { } on || !RemotePath.IsName(name)) return false;
        var path = RemotePath.Join(place, name);
        return await WorkAsync("FilesCreate", path, (there, _, _) => { there(() => FileWork.Create(on.Share(path))); return App.Text("OutcomeDone"); }, name);
    }

    internal async Task<bool> RenameAsync(string name, string next)
    {
        if (computer is not { } on || !RemotePath.IsName(next) || name == next) return false;
        string from = RemotePath.Join(place, name), to = RemotePath.Join(place, next);
        if (RemotePath.BelongsToWindows(from)) { State.Text = string.Format(App.Text("FileProtected"), from); return false; }
        return await WorkAsync("FilesRename", from + " → " + next, (there, _, _) => { there(() => FileWork.Rename(on.Share(from), on.Share(to))); return App.Text("OutcomeDone"); }, next);
    }

    internal async Task<bool> DeleteAsync(IReadOnlyList<FileEntry> items)
    {
        if (computer is not { } on || items.Count == 0) return false;
        var paths = items.Select(i => RemotePath.Join(place, i.Name)).ToArray();
        if (paths.FirstOrDefault(RemotePath.BelongsToWindows) is { } needed) { State.Text = string.Format(App.Text("FileProtected"), needed); return false; }
        if (!Confirm(App.Text("FilesDelete"), string.Format(App.Text("FilesDeleteConfirm"), on.Snapshot.ComputerName, Spell(paths)))) return false;
        return await WorkAsync("FilesDelete", string.Join(", ", paths), (there, _, cancellation) =>
        {
            there(() => { foreach (var path in paths) FileWork.Delete(on.Share(path), cancellation); });
            return App.Text("OutcomeDone");
        });
    }

    /// <summary>A folder opens here. Of a file a copy opens in the program that belongs to it; programs are only copied.</summary>
    internal async Task<bool> OpenAsync(FileEntry entry)
    {
        if (computer is not { } on || working is not null) return false;
        if (entry.IsFolder) { await GoAsync(RemotePath.Join(place, entry.Name)); return true; }
        var ending = Path.GetExtension(entry.Name);
        if (Programs.Contains(ending, StringComparer.OrdinalIgnoreCase) || ending.Length > 1 && AssocIsDangerous(ending)) { State.Text = string.Format(App.Text("FileIsProgram"), entry.Name); return false; }
        var folder = Path.Combine(Opened, Guid.NewGuid().ToString("N"));
        var copy = Path.Combine(folder, entry.Name);
        var path = RemotePath.Join(place, entry.Name);
        if (!await WorkAsync("FilesOpen", path, (there, progress, cancellation) =>
        {
            Directory.CreateDirectory(folder);
            FileWork.Copy([on.Share(path)], folder, progress, cancellation, here: there);
            // Whoever changes the copy is told so when saving, instead of believing that the target has it.
            File.SetAttributes(copy, FileAttributes.ReadOnly);
            return string.Format(App.Text("FileOpened"), entry.Name);
        }, changes: false)) return false;
        try { OpenFile(copy); return true; }
        catch (Win32Exception e) { State.Text = entry.Name + ": " + e.Message; return false; }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern bool AssocIsDangerous(string ending);

    // ----- What the user presses.

    private void RowChanged(object sender, SelectionChangedEventArgs e) => Ready();
    private void SearchChanged(object sender, TextChangedEventArgs e) => Render();
    private void ProtectedChanged(object sender, RoutedEventArgs e) => Render();
    private void HaltClick(object sender, RoutedEventArgs e) => working?.Cancel();
    private void BackClick(object sender, RoutedEventArgs e) => Closed?.Invoke();
    private async void ReloadClick(object sender, RoutedEventArgs e) => await GoAsync(place);
    private async void UpClick(object sender, RoutedEventArgs e) => await UpAsync();
    private async Task UpAsync() { if (RemotePath.Parent(place) is { } folder) await GoAsync(folder, place[(place.LastIndexOf('\\') + 1)..]); }

    private async void AddressKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (RemotePath.Parse(Address.Text) is { } to) await GoAsync(to);
        else State.Text = App.Text("FilesAddressInvalid");
    }

    private async void RowDoubleClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && Ui.Above<DataGridRow>(e.OriginalSource)?.Item is FileRow row) await OpenAsync(row.Entry);
    }

    private void RightPressed(object sender, MouseButtonEventArgs e)
    {
        // The menu works on the row under the pointer, unless that belongs to what is chosen already.
        if (Ui.Above<DataGridRow>(e.OriginalSource) is { IsSelected: false } row) Grid.SelectedItem = row.Item;
    }

    private async void KeyPressed(object sender, KeyEventArgs e)
    {
        var chosen = Chosen;
        switch (e.Key)
        {
            case Key.Enter when chosen.Length == 1: e.Handled = true; await OpenAsync(chosen[0]); break;
            case Key.Back: e.Handled = true; await UpAsync(); break;
            case Key.F5: e.Handled = true; await GoAsync(place); break;
            case Key.F2 when chosen.Length == 1: e.Handled = true; await AskRenameAsync(chosen[0]); break;
            case Key.Delete when chosen.Length > 0: e.Handled = true; await DeleteAsync(chosen); break;
        }
    }

    private async void OpenClick(object sender, RoutedEventArgs e) { if (Chosen is [var entry, ..]) await OpenAsync(entry); }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        var chosen = Chosen;
        var dialog = new OpenFolderDialog { Title = App.Text("FilesSave") };
        if (chosen.Length > 0 && dialog.ShowDialog(Window.GetWindow(this)) == true) await SaveAsync(chosen, dialog.FolderName);
    }

    private async void SendClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = App.Text("FilesSend"), Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await SendAsync(dialog.FileNames);
    }

    private async void SendFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = App.Text("FilesSendFolder"), Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await SendAsync(dialog.FolderNames);
    }

    private async void CreateClick(object sender, RoutedEventArgs e)
    {
        if (PromptWindow.Ask(Window.GetWindow(this), App.Text("FilesCreate"), App.Text("FileNameAsk"), App.Text("FilesCreate")) is { } name) await CreateAsync(name);
    }

    private async void RenameClick(object sender, RoutedEventArgs e) { if (Chosen is [var entry]) await AskRenameAsync(entry); }
    private async Task AskRenameAsync(FileEntry entry)
    {
        if (PromptWindow.Ask(Window.GetWindow(this), App.Text("FilesRename"), App.Text("FileNameAsk"), entry.Name, !entry.IsFolder) is { } name) await RenameAsync(entry.Name, name);
    }

    private async void RemoveClick(object sender, RoutedEventArgs e) => await DeleteAsync(Chosen);

    private void CopyPathClick(object sender, RoutedEventArgs e) =>
        State.Text = App.Text(Ui.TryCopy(string.Join(Environment.NewLine, Chosen.Select(c => RemotePath.Join(place, c.Name)))) ? "Copied" : "CopyFailed");

    private void DetailsClick(object sender, RoutedEventArgs e)
    {
        if (Chosen is not [var entry, ..] || computer is null) return;
        var row = new FileRow(entry, Culture);
        new DetailsWindow(entry.Name, App.Text("Tool_Files") + " · " + computer.Snapshot.ComputerName,
        [
            new(App.Text("ItemName"), entry.Name), new(App.Text("FilePath"), RemotePath.Join(place, entry.Name)), new(App.Text("FileShare"), computer.Share(RemotePath.Join(place, entry.Name))), new(App.Text("FileKind"), row.Kind),
            new(App.Text("FileSize"), entry.Size is { } size ? $"{row.Size} ({size.ToString("#,0", Culture)} B)" : ""), new(App.Text("FileModified"), entry.Modified.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
            new(App.Text("FileCreated"), entry.Created.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)), new(App.Text("FileAttributes"), entry.Attributes.ToString())
        ]) { Owner = Window.GetWindow(this) }.Show();
    }

    private void FilesOver(object sender, DragEventArgs e)
    {
        e.Effects = working is null && entries is not null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void FilesDropped(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) await SendAsync(paths);
    }
}
