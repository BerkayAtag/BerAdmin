using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>Runs one catalog command at a time, here or on the connected computer, and shows what it printed.</summary>
public partial class OutputPanel : UserControl
{
    private CancellationTokenSource? active;
    private int shown;

    public OutputPanel() => InitializeComponent();

    public void Stop()
    {
        var run = active;
        active = null;
        run?.Cancel();
        StopButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>For another computer: nothing of the last one stays on the screen.</summary>
    public void Clear()
    {
        Stop();
        shown++;
        Heading.SetResourceReference(TextBlock.TextProperty, "Output");
        State.SetResourceReference(TextBlock.TextProperty, "OutputIdle");
        Body.Text = "";
        CopyButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>Checking takes seconds, repairing Windows can take the better part of an hour.</summary>
    internal static TimeSpan Budget(ReadyCommand command, bool remote) => !remote ? CommandRunner.Timeout
        : TimeSpan.FromMinutes(command.Category == CommandCategory.Repair ? 90 : 5);

    /// <param name="computer">Where the command runs; null for this computer.</param>
    internal async Task RunAsync(CommandPlan plan, IConnectedComputer? computer = null)
    {
        var command = plan.Command;
        var name = App.Text("Cmd_" + command.Id);
        // On a connected computer the account decides; Windows here has nothing to ask.
        var elevated = command.NeedsElevation && computer is null;
        if ((command.ChangesSystem || elevated) && !Ui.Confirm(Window.GetWindow(this), name, string.Format(App.Text(
                computer is not null ? "ConfirmRemote" : command.ChangesSystem ? "ConfirmChange" : "ConfirmElevated"),
                name, plan.Display, computer?.Snapshot.ComputerName, computer?.AccountName)))
            return;

        Stop();
        var current = ++shown;
        var title = Titles.On(name, computer);
        Heading.Text = computer is null ? name : name + " · " + computer.Snapshot.ComputerName;
        Body.Text = "> " + plan.Display;
        CopyButton.Visibility = Visibility.Collapsed;

        if (elevated)
        {
            bool started;
            try { started = CommandRunner.RunElevated(plan); }
            catch (Exception e) when (e is Win32Exception or RemoteFailure) { Finish("Failed", plan, title, e is RemoteFailure blocked ? blocked.Text : e.Message); return; }
            Finish(started ? "Elevated" : "Canceled", plan, title, "");
            return;
        }

        using var run = new CancellationTokenSource();
        active = run;
        Show("Running");
        StopButton.Visibility = Visibility.Visible;
        var budget = Budget(command, computer is not null);
        try
        {
            var result = computer is null ? await CommandRunner.RunAsync(plan, run.Token)
                : await RemoteAsync(command, computer, budget, new Progress<string>(text =>
                {
                    if (active != run) return;
                    Body.Text = "> " + plan.Display + Environment.NewLine + Environment.NewLine + text;
                    Body.ScrollToEnd();
                }), run.Token);
            if (active != run) return;
            // A report that is still on its way must not overwrite the complete text.
            active = null;
            Body.Text = "> " + plan.Display + Environment.NewLine + Environment.NewLine + result.Output;
            Finish(result.ExitCode == 0 ? "Done" : "DoneWithCode", plan, title, result.Output, result.ExitCode);
            CopyButton.Visibility = Visibility.Visible;
            StopButton.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            App.Log.Add(new(DateTimeOffset.Now, title, plan.Display, App.Text("OutcomeCanceled"), ""));
            // A newer command owns the panel when this one was replaced.
            if (current == shown) Show("Canceled");
        }
        catch (TimeoutException) { if (active == run) Finish("Timeout", plan, title, "", (int)budget.TotalMinutes); }
        catch (Exception e) when (e is Win32Exception or RemoteFailure or InventoryNameException or IOException)
        {
            if (active == run) Finish("Failed", plan, title, e is Win32Exception ? e.Message : ConnectedComputerExtensions.Explain(e));
        }
        finally
        {
            if (active == run)
            {
                active = null;
                StopButton.Visibility = Visibility.Collapsed;
            }
        }
    }

    private static async Task<CommandResult> RemoteAsync(ReadyCommand command, IConnectedComputer computer, TimeSpan budget,
        IProgress<string> live, CancellationToken cancellation)
    {
        var answer = await computer.RunAsync(command.TargetBody, budget, cancellation, command.PrintsUnicode, command.ShowsProgress, live);
        return new(answer.Exit ?? -1, SessionLog.Trim(answer.Text));
    }

    private void Show(string outcome, int code = 0) =>
        State.Text = string.Format(App.Text("Outcome" + outcome), code);

    private void Finish(string outcome, CommandPlan plan, string title, string output, int code = 0)
    {
        Show(outcome, code);
        if (outcome == "Failed") Body.Text = "> " + plan.Display + Environment.NewLine + Environment.NewLine + output;
        App.Log.Add(new(DateTimeOffset.Now, title, plan.Display, string.Format(App.Text("Outcome" + outcome), code), output));
    }

    private void StopClick(object sender, RoutedEventArgs e) => Stop();

    private void CopyClick(object sender, RoutedEventArgs e) =>
        State.Text = App.Text(Ui.TryCopy(Body.Text) ? "Copied" : "CopyFailed");
}
