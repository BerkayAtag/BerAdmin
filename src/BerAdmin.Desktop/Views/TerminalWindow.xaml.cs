using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>
/// PowerShell or CMD of the connected computer. What is typed goes to the target and is neither read nor kept by BerAdmin;
/// the session log only says when the window was opened and how it ended.
/// </summary>
public partial class TerminalWindow : Window, ISession
{
    private readonly IConnectedComputer computer;
    private readonly HandoffKind kind;
    private readonly TerminalView view = new();
    private readonly CancellationTokenSource gone = new();
    private readonly Launch launch;
    private readonly Button again;
    private ITerminal? terminal;

    internal TerminalWindow(IConnectedComputer computer, HandoffKind kind)
    {
        (this.computer, this.kind) = (computer, kind);
        InitializeComponent();
        Bar.Attach(computer);
        launch = new(Bar.Note);
        again = Bar.Add("TerminalAgain", () => _ = StartAsync());
        Bar.Add("OpenNative", async () => await launch.RunAsync(computer, kind, Kind));
        Title = Kind + " · " + Titles.Name(computer);
        AutomationProperties.SetAutomationId(this, "Terminal_" + kind);
        DockPanel.SetDock(view.Bar, Dock.Right);
        view.Bar.Margin = new Thickness(6, 0, 0, 0);
        Frame.Children.Add(view.Bar);
        Frame.Children.Add(view);
        view.Typed += keys => terminal?.Send(keys);
        view.Sized += (columns, rows) => terminal?.Resize(columns, rows);
        SourceInitialized += (_, _) => Ui.TitleBar(this);
        Loaded += (_, _) => { view.Focus(); if (Session is null) _ = StartAsync(); };
        Activated += (_, _) => view.Focus();
        Closed += (_, _) =>
        {
            gone.Cancel();
            launch.Stop();
            Bar.Detach();
            terminal?.Dispose();
            terminal = null;
        };
    }

    private string Kind => kind == HandoffKind.PowerShell ? "PowerShell" : "CMD";
    internal TerminalView View => view;
    public bool IsLive => terminal is not null;
    /// <summary>For checks: ends with the session.</summary>
    internal Task? Session { get; private set; }

    private Task StartAsync() => Session is { IsCompleted: false } ? Session : Session = RunAsync();

    private async Task RunAsync()
    {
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
        Record(outcome);
        view.Accepts = false;
        view.InvalidateVisual();
        Bar.Say(outcome, "Bad");
        again.Visibility = Visibility.Visible;
    }

    private void Say(string key, string light) => Bar.Say(key.Length > 0 ? App.Text(key) : "", light);
    private void Record(string text) => App.Log.Add(new(DateTimeOffset.Now, Titles.On(Kind, computer), "", text, ""));
}
