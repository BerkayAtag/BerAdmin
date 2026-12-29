using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace BerAdmin.Desktop.Views;

/// <summary>
/// Shown while there is no PsExec: the user adds the file or lets BerAdmin download it. A file that already lies in the folder
/// needs neither, only the consent to Microsoft's terms.
/// </summary>
public partial class PsExecWindow : Window
{
    private readonly CancellationTokenSource closing = new();
    private bool busy, looking;
    public string? ProgramPath { get; private set; }

    /// <summary>A copy that is ready to start, asking only when there is none yet. Null when the user gives up.</summary>
    internal static async Task<string?> ObtainAsync(Window owner)
    {
        if (PsExec.Accepted && (await PsExec.FindAsync()).Path is { } ready) return ready;
        var window = new PsExecWindow { Owner = owner };
        return window.ShowDialog() == true ? window.ProgramPath : null;
    }

    public PsExecWindow()
    {
        InitializeComponent();
        FolderPath.Text = PsExec.Folder;
        LicenseLink.Tag = PsExec.License;
        PackageLink.Tag = PsExec.Package;
        PackageLink.Inlines.Add(PsExec.Package);
        Loaded += async (_, _) => await LookAsync();
        // The user comes back from Explorer, where the file was just put into the folder.
        Activated += async (_, _) => await LookAsync();
        Closed += (_, _) => closing.Cancel();
    }

    /// <summary>Takes up what lies in the folder, and says why when it cannot.</summary>
    internal async Task LookAsync()
    {
        if (busy || looking) return;
        looking = true;
        var found = await PsExec.FindAsync();
        looking = false;
        if (busy || closing.IsCancellationRequested) return;
        if (found.Path is null)
        {
            Choices.Visibility = Visibility.Visible;
            Accept.Visibility = Visibility.Collapsed;
            if (found.Refused is not null) Show(found.Refused);
            return;
        }
        if (PsExec.Accepted) { Finish(found.Path); return; }
        ProgramPath = found.Path;
        Choices.Visibility = Visibility.Collapsed;
        Accept.Visibility = Visibility.Visible;
        Show("PsExecFound", found.Path);
        Accept.Focus();
    }

    internal Task AddAsync(string file) => PrepareAsync(() => PsExec.AddAsync(file));

    private async Task PrepareAsync(Func<Task<string>> work)
    {
        if (busy) return;
        busy = true;
        Choices.IsEnabled = false;
        Show("PsExecWorking");
        try
        {
            var path = await work();
            if (!closing.IsCancellationRequested) Finish(path);
        }
        catch (PsExecRefused refused) { Show(refused); }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Show("PsExecFailedDownload", error.Message);
        }
        finally
        {
            Choices.IsEnabled = true;
            busy = false;
        }
    }

    private void Finish(string path)
    {
        PsExec.Accept();
        ProgramPath = path;
        DialogResult = true;
    }

    private void Show(PsExecRefused refused) => Show(refused.Key, refused.File, refused.Message);

    private void Show(string key, params object[] values)
    {
        State.Text = string.Format(App.Text(key), values);
        State.Visibility = Visibility.Visible;
    }

    private void AcceptClick(object sender, RoutedEventArgs e) => Finish(ProgramPath!);

    private async void DownloadClick(object sender, RoutedEventArgs e) => await PrepareAsync(() => PsExec.DownloadAsync(closing.Token));

    private async void AddClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = App.Text("PsExecAddTitle"), Filter = App.Text("PsExecFilter") + "|PsExec*.exe;*.zip|" + App.Text("PsExecAllFiles") + "|*.*",
            InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
        };
        if (dialog.ShowDialog(this) == true) await AddAsync(dialog.FileName);
    }

    private void FileOver(object sender, DragEventArgs e)
    {
        e.Effects = !busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void FileDropped(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) await AddAsync(files[0]);
    }

    private void FolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(PsExec.Folder);
            using var process = Process.Start(new ProcessStartInfo(PsExec.Folder) { UseShellExecute = true });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception) { Show("PsExecNoFolder", error.Message); }
    }

    private void LinkClick(object sender, RoutedEventArgs e)
    {
        try { using var process = Process.Start(new ProcessStartInfo((string)((FrameworkContentElement)sender).Tag) { UseShellExecute = true }); }
        catch (Win32Exception error) { Show("PsExecNoFolder", error.Message); }
    }
}
