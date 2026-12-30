using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>Runs one catalog command at a time, here or on the connected computer, and shows what it prints.</summary>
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

    /// <summary>Checking takes seconds, repairing Windows can take the better part of an hour.</summary>
    internal static TimeSpan Budget(ReadyCommand command, bool remote) => command.Category == CommandCategory.Repair ? TimeSpan.FromMinutes(90)
        : remote ? TimeSpan.FromMinutes(5) : CommandRunner.Timeout;

    /// <summary>Asks before a command that changes something or needs an administrator.</summary>
    /// <param name="computer">Where the command runs; null for this computer.</param>
    internal static bool Allowed(CommandPlan plan, IConnectedComputer? computer, Window? owner)
    {
        // On a connected computer the account decides; Windows here has nothing to ask.
        if (!plan.Command.ChangesSystem && (!plan.Command.NeedsElevation || computer is not null)) return true;
        var name = App.Text("Cmd_" + plan.Command.Id);
        return Ask(owner, name, string.Format(App.Text(computer is not null ? "ConfirmRemote" : plan.Command.ChangesSystem ? "ConfirmChange" : "ConfirmElevated"),
            name, plan.Display, computer?.Snapshot.ComputerName, computer?.AccountName));
    }
    /// <summary>Replaced in checks, where nobody answers a question.</summary>
    internal static Func<Window?, string, string, bool> Ask { get; set; } = Ui.Confirm;

    /// <summary>Whether it may run was asked before. See <see cref="Allowed"/>.</summary>
    /// <param name="computer">Where the command runs; null for this computer.</param>
    internal async Task RunAsync(CommandPlan plan, IConnectedComputer? computer = null)
    {
        var command = plan.Command;
        var name = App.Text("Cmd_" + command.Id);
        Stop();
        var current = ++shown;
        var title = Titles.On(name, computer);
        Heading.Text = name;
        Body.Text = "> " + plan.Display;
        CopyButton.Visibility = Visibility.Collapsed;

        using var run = new CancellationTokenSource();
        active = run;
        Show("Running");
        StopButton.Visibility = Visibility.Visible;
        var budget = Budget(command, computer is not null);
        try
        {
            var live = new Progress<string>(text =>
            {
                if (active != run) return;
                Body.Text = "> " + plan.Display + Environment.NewLine + Environment.NewLine + text;
                Body.ScrollToEnd();
            });
            var result = computer is not null ? await RemoteAsync(command, computer, budget, live, run.Token)
                : command.NeedsElevation ? await ElevatedHost.RunAsync(command, budget, live, run.Token) : await CommandRunner.RunAsync(plan, run.Token);
            if (active != run) return;
            // Windows' prompt was answered with no.
            if (result is null) { Finish("Canceled", plan, title, ""); return; }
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
        var answer = await computer.RunAsync(command, budget, live, cancellation);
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
