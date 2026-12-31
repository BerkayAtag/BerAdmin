using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>Says which computer the pages below work on, and as whom. What an administrator needs most opens from here.</summary>
public partial class SessionBar : UserControl
{
    private Desk? desk;
    public event Action? CloseRequested;

    public SessionBar()
    {
        InitializeComponent();
        App.LanguageChanged += Render;
    }

    internal void Attach(Desk next)
    {
        desk = next;
        next.Changed += Light;
        Light();
        // Nobody needs the desktop in front of which they sit.
        Rdp.Visibility = next.Computer.IsHere ? Visibility.Collapsed : Visibility.Visible;
        Close.SetResourceReference(ContentControl.ContentProperty, next.Computer.IsHere ? "SessionLeave" : "SessionDisconnect");
        Render();
    }

    /// <summary>A light on the button of what goes on in the main window, also out of sight: a click brings it back.</summary>
    private void Light()
    {
        void Of(UIElement light, Func<Pane, bool> which) =>
            light.Visibility = desk is not null && desk.Panes.Any(p => p.Own is null && p.IsLive && which(p)) ? Visibility.Visible : Visibility.Collapsed;
        Of(PowerShellLight, p => p is TerminalPane { Shell: HandoffKind.PowerShell });
        Of(CommandPromptLight, p => p is TerminalPane { Shell: HandoffKind.CommandPrompt });
        Of(ScriptLight, p => p is ToolPane { Tool.Id: "PowerShellIse" });
        Of(FilesLight, p => p is ToolPane { Tool.Id: "Files" });
        Of(RdpLight, p => p is RemoteDesktopPane);
    }

    private void Render()
    {
        if (desk?.Computer is not { } computer) return;
        Computer.Text = Titles.Name(computer);
        Details.Text = Titles.Details(computer);
    }

    private void ShellClick(object sender, RoutedEventArgs e) => desk?.OpenTerminal(Enum.Parse<HandoffKind>(((Button)sender).Name));
    private void DesktopClick(object sender, RoutedEventArgs e) => desk?.OpenDesktop();
    private void ScriptClick(object sender, RoutedEventArgs e) => desk?.Open(Toolbox.TargetTool("PowerShellIse"));
    private void FilesClick(object sender, RoutedEventArgs e) => desk?.Open(Toolbox.TargetTool("Files"));
    private void CloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}

/// <summary>Opens one of Windows' own windows for the connected computer, says how that went and keeps the record.</summary>
internal sealed class Launch(TextBlock note)
{
    private CancellationTokenSource? active;
    private int turn;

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
        var mine = ++turn;
        void Record(string text) => App.Log.Add(new(DateTimeOffset.Now, Titles.On(title, computer), "", text, ""));
        void Later(string text)
        {
            Record(text);
            if (mine != turn) return;
            note.Text = title + ": " + text;
            note.Visibility = Visibility.Visible;
        }
        note.Visibility = Visibility.Visible;
        note.Text = App.Text(kind == HandoffKind.Registry ? "RegistryOpening" : "VerifyClient");
        string outcome;
        try
        {
            await computer.OpenAsync(kind, Later, run.Token);
            outcome = App.Text(kind == HandoffKind.Registry ? "RegistryReady" : "ClientStarted");
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { return; }
        catch (System.ComponentModel.Win32Exception e)
        {
            // Some editions do not include every console, for example Group Policy on Home.
            outcome = e.NativeErrorCode switch
            {
                1223 => App.Text("OutcomeCanceled"),
                2 or 3 => App.Text("ClientFailed") + " " + e.Message,
                _ => string.Format(App.Text("ClientRefused"), e.NativeErrorCode, e.Message)
            };
        }
        catch (Exception e) when (e is RemoteFailure or InventoryNameException or TimeoutException or System.IO.IOException)
        {
            outcome = ConnectedComputerExtensions.Explain(e);
        }
        // Connecting the registry goes on when the user has gone to another page, whose own message then stays.
        if (active == run || active is null) note.Text = title + ": " + outcome;
        if (active == run) active = null;
        Record(outcome);
    }
}

internal static class Titles
{
    /// <summary>The name of a computer the way it reports it, and the one it was reached under when that is another one.</summary>
    public static string Name(IConnectedComputer computer)
    {
        var reported = computer.Snapshot.ComputerName;
        var typed = computer.Endpoint.Fqdn;
        // An address book that is out of date leads to another computer; both names are shown then.
        return typed.Split('.')[0].Equals(reported, StringComparison.OrdinalIgnoreCase) || typed == computer.Endpoint.Address.ToString()
            ? reported : reported + "  (" + typed + ")";
    }

    /// <summary>Where it is, as whom BerAdmin works there and which way it takes.</summary>
    public static string Details(IConnectedComputer computer) => computer switch
    {
        // For the user who sits here nothing is missing. An account was chosen to have more.
        AccountComputer { IsAdministrator: false } => string.Format(App.Text("SessionHereLimited"), computer.AccountName),
        { IsHere: true } => string.Format(App.Text("SessionHere"), computer.AccountName),
        _ => string.Format(App.Text("SessionDetails"), computer.Endpoint.Address, computer.AccountName, computer.Route)
    };

    /// <summary>For the session log, which can cover several computers.</summary>
    public static string On(string title, IConnectedComputer? computer) => computer is null ? title
        : title + " · " + computer.Snapshot.ComputerName + " (" + computer.AccountName + ")";
}
