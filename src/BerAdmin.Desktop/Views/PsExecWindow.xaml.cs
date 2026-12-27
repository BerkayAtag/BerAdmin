using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace BerAdmin.Desktop.Views;

/// <summary>Shown once: what PsExec is, Microsoft's terms, the download, and the folder to use when there is no download.</summary>
public partial class PsExecWindow : Window
{
    private readonly CancellationTokenSource closing = new();
    public string? ProgramPath { get; private set; }

    /// <summary>A copy that is ready to start, asking only when there is none yet. Null when the user gives up.</summary>
    internal static async Task<string?> ObtainAsync(Window owner)
    {
        if (PsExec.Accepted && await PsExec.FindAsync() is { } ready) return ready;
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
        Closed += (_, _) => closing.Cancel();
    }

    private async void AcceptClick(object sender, RoutedEventArgs e)
    {
        Accept.IsEnabled = false;
        Show("PsExecWorking");
        try
        {
            ProgramPath = await PsExec.FindAsync();
            if (ProgramPath is null)
            {
                await PsExec.DownloadAsync(closing.Token);
                ProgramPath = await PsExec.FindAsync();
            }
            if (closing.IsCancellationRequested) return;
            if (ProgramPath is not null) { DialogResult = true; return; }
            Show("PsExecFailedDownload", App.Text("PsExecForged"));
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or InvalidDataException
            or UnauthorizedAccessException or Win32Exception)
        {
            if (closing.IsCancellationRequested) return;
            Show("PsExecFailedDownload", error.Message);
        }
        Accept.SetResourceReference(ContentProperty, "PsExecRetry");
        Accept.IsEnabled = true;
    }

    private void Show(string key, params object[] values)
    {
        State.Text = string.Format(App.Text(key), values);
        State.Visibility = Visibility.Visible;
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
