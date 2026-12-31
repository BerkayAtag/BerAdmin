using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>
/// PowerShell or CMD of the connected computer. What is typed goes to the target and is neither read nor kept by BerAdmin;
/// the session log only says when it was opened and how it ended.
/// </summary>
public partial class TerminalPane : Pane
{
    private readonly IConnectedComputer computer;
    private readonly HandoffKind kind;
    private readonly TerminalView view = new();
    private readonly CancellationTokenSource gone = new();
    private readonly Launch launch;
    private readonly Button again;
    private ITerminal? terminal;
    private bool live;

    internal TerminalPane(IConnectedComputer computer, HandoffKind kind)
    {
        (this.computer, this.kind) = (computer, kind);
        InitializeComponent();
        Begin(Bar, computer, "Terminal_" + kind);
        launch = new(Bar.Note);
        again = Bar.Add("TerminalAgain", () => _ = StartAsync());
        Bar.Add("OpenNative", async () => await launch.RunAsync(computer, kind, Kind));
        DockPanel.SetDock(view.Bar, Dock.Right);
        view.Bar.Margin = new Thickness(6, 0, 0, 0);
        Frame.Children.Add(view.Bar);
        Frame.Children.Add(view);
        view.Typed += keys => terminal?.Send(keys);
        view.Sized += (columns, rows) => terminal?.Resize(columns, rows);
        Loaded += (_, _) => { view.Focus(); if (Session is null) _ = StartAsync(); };
    }

    private protected override void Stop()
    {
        gone.Cancel();
        launch.Stop();
        terminal?.Dispose();
        terminal = null;
    }

    private protected override string Named => Kind;
    internal override (Size Usual, Size Least) Room => (new(1040, 640), new(420, 260));
    internal override void Enter() => view.Focus();

    private string Kind => kind == HandoffKind.PowerShell ? "PowerShell" : "CMD";
    internal TerminalView View => view;
    internal HandoffKind Shell => kind;
    /// <summary>The session is open, or on its way.</summary>
    public override bool IsLive => live;
    private bool Live { set { live = value; Tell(); } }
    internal override bool IsSession => true;
    /// <summary>For checks: there is a shell that takes what is typed.</summary>
    internal bool IsOpen => terminal is not null;
    /// <summary>For checks: ends with the session.</summary>
    internal Task? Session { get; private set; }

    private Task StartAsync() => Session is { IsCompleted: false } ? Session : Session = RunAsync();

    private async Task RunAsync()
    {
        Live = true;
        again.Visibility = Visibility.Collapsed;
        view.Clear();
        view.Accepts = true;
        view.Focus();
        var outcome = "";
        var retried = false;
        while (true)
        {
            Say("TerminalOpening", "Warn");
            var clock = Stopwatch.StartNew();
            int code;
            try
            {
                var (columns, rows) = (view.Screen.Columns, view.Screen.Rows);
                var opened = await computer.TerminalAsync(kind, columns, rows, gone.Token);
                if (gone.IsCancellationRequested) { opened.Dispose(); return; }
                terminal = opened;
                if ((columns, rows) != (view.Screen.Columns, view.Screen.Rows)) opened.Resize(view.Screen.Columns, view.Screen.Rows);
                opened.Listen(view.Write);
                Say("", "Good");
                if (!retried) Record(App.Text("ClientStarted"));
                code = await opened.Ended;
                terminal = null;
                opened.Dispose();
            }
            catch (OperationCanceledException) { return; }
            // Windows before version 1809 lends no console to another program's window.
            catch (EntryPointNotFoundException) { outcome = App.Text("TerminalTooOld"); break; }
            catch (Exception e) when (ConnectedComputerExtensions.IsExpected(e) || e is ObjectDisposedException) { outcome = ConnectedComputerExtensions.Explain(e); break; }
            if (gone.IsCancellationRequested) return;
            // The last lines may still be on their way to the screen.
            view.Take();
            if (code == 0)
            {
                Record(App.Text("TerminalEnded"));
                Close();
                return;
            }
            var pause = retried || clock.Elapsed > TimeSpan.FromSeconds(8) || computer.Route != "PsExec" ? 0 : RemoteShell.Pause(code);
            outcome = string.Format(App.Text("ShellEnded"), code, new Win32Exception(code).Message);
            if (pause == 0) break;
            retried = true;
            Bar.Say(string.Format(App.Text("ShellRetry"), pause), "Warn");
            try { await Task.Delay(TimeSpan.FromSeconds(pause), gone.Token); } catch (OperationCanceledException) { return; }
        }
        Live = false;
        Record(outcome);
        view.Accepts = false;
        view.InvalidateVisual();
        Bar.Say(outcome, "Bad");
        again.Visibility = Visibility.Visible;
    }

    private void Say(string key, string light) => Bar.Say(key.Length > 0 ? App.Text(key) : "", light);
    private void Record(string text) => App.Log.Add(new(DateTimeOffset.Now, Titles.On(Kind, computer), "", text, ""));
}
