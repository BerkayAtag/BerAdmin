using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>Says which computer the pages below work on, and as whom. The windows an administrator needs most open here.</summary>
public partial class SessionBar : UserControl
{
    private readonly Launch launch;
    private IConnectedComputer? computer;
    public event Action? CloseRequested;
    public event Action? FilesRequested;

    public SessionBar()
    {
        InitializeComponent();
        launch = new(Note);
        App.LanguageChanged += Render;
    }

    internal void Attach(IConnectedComputer? next)
    {
        computer = next;
        Note.Visibility = Visibility.Collapsed;
        Remote.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        Close.SetResourceReference(ContentControl.ContentProperty, next is null ? "SessionLeave" : "SessionDisconnect");
        Render();
    }

    public void Stop() => launch.Stop();

    /// <summary>The last message belongs to the page on which it appeared.</summary>
    public void ClearNote() => Note.Visibility = Visibility.Collapsed;

    private void Render()
    {
        if (computer is null)
        {
            Computer.Text = Environment.MachineName;
            Details.Text = App.Text("SessionLocal");
            return;
        }
        var reported = computer.Snapshot.ComputerName;
        var typed = computer.Endpoint.Fqdn;
        // An address book that is out of date leads to another computer; both names are shown then.
        Computer.Text = typed.Split('.')[0].Equals(reported, StringComparison.OrdinalIgnoreCase) || typed == computer.Endpoint.Address.ToString()
            ? reported : reported + "  (" + typed + ")";
        Details.Text = string.Format(App.Text("SessionDetails"), computer.Endpoint.Address, computer.AccountName, computer.Route);
    }

    private async void OpenClick(object sender, RoutedEventArgs e)
    {
        if (computer is null) return;
        var kind = Enum.Parse<HandoffKind>(((Button)sender).Name);
        await launch.RunAsync(computer, kind, (string)((Button)sender).Content);
    }

    private void FilesClick(object sender, RoutedEventArgs e) => FilesRequested?.Invoke();
    private void CloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}

/// <summary>Opens a window for the connected computer, says how that went and keeps the record.</summary>
internal sealed class Launch(TextBlock note)
{
    private CancellationTokenSource? active;

    public void Stop()
    {
        active?.Cancel();
        active = null;
    }

    public async System.Threading.Tasks.Task RunAsync(IConnectedComputer computer, HandoffKind kind, string title)
    {
        Stop();
        using var run = new CancellationTokenSource();
        active = run;
        note.Visibility = Visibility.Visible;
        note.Text = App.Text(kind == HandoffKind.Registry ? "RegistryOpening" : "VerifyClient");
        string outcome;
        try
        {
            await computer.OpenAsync(kind, run.Token);
            outcome = App.Text(kind == HandoffKind.Registry ? "RegistryReady" : "ClientStarted");
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { return; }
        catch (System.ComponentModel.Win32Exception e)
        {
            // Some editions do not include every console, for example Group Policy on Home.
            outcome = e.NativeErrorCode == 1223 ? App.Text("OutcomeCanceled") : App.Text("ClientFailed") + " " + e.Message;
        }
        catch (Exception e) when (e is RemoteFailure or InventoryNameException or TimeoutException or System.IO.IOException)
        {
            outcome = ConnectedComputerExtensions.Explain(e);
        }
        // Connecting the registry goes on when the user has gone to another page, whose own message then stays.
        if (active == run || active is null) note.Text = title + ": " + outcome;
        if (active == run) active = null;
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(title, computer), "", outcome, ""));
    }
}

internal static class Titles
{
    /// <summary>For the session log, which can cover several computers.</summary>
    public static string On(string title, IConnectedComputer? computer) => computer is null ? title
        : title + " · " + computer.Snapshot.ComputerName + " (" + computer.AccountName + ")";
}
