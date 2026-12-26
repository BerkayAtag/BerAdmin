using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>Runs one catalog command at a time and shows what it printed.</summary>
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

    public async Task RunAsync(CommandPlan plan)
    {
        var id = plan.Command.Id;
        var name = App.Text("Cmd_" + id);
        if ((plan.Command.ChangesSystem || plan.Command.NeedsElevation) && !Ui.Confirm(Window.GetWindow(this), name,
                string.Format(App.Text(plan.Command.ChangesSystem ? "ConfirmChange" : "ConfirmElevated"), name, plan.Display)))
            return;

        Stop();
        var current = ++shown;
        Heading.Text = name;
        Body.Text = "> " + plan.Display;
        CopyButton.Visibility = Visibility.Collapsed;

        if (plan.Command.NeedsElevation)
        {
            bool started;
            try { started = CommandRunner.RunElevated(plan); }
            catch (Win32Exception e) { Finish("Failed", plan, name, e.Message); return; }
            Finish(started ? "Elevated" : "Canceled", plan, name, "");
            return;
        }

        using var run = new CancellationTokenSource();
        active = run;
        Show("Running");
        StopButton.Visibility = Visibility.Visible;
        try
        {
            var result = await CommandRunner.RunAsync(plan, run.Token);
            if (active != run) return;
            Body.Text = "> " + plan.Display + Environment.NewLine + Environment.NewLine + result.Output;
            Finish(result.ExitCode == 0 ? "Done" : "DoneWithCode", plan, name, result.Output, result.ExitCode);
            CopyButton.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            App.Log.Add(new(DateTimeOffset.Now, name, plan.Display, App.Text("OutcomeCanceled"), ""));
            // A newer command owns the panel when this one was replaced.
            if (current == shown) Show("Canceled");
        }
        catch (TimeoutException) { if (active == run) Finish("Timeout", plan, name, ""); }
        catch (Win32Exception e) { if (active == run) Finish("Failed", plan, name, e.Message); }
        finally
        {
            if (active == run)
            {
                active = null;
                StopButton.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void Show(string outcome, int code = 0) =>
        State.Text = string.Format(App.Text("Outcome" + outcome), code);

    private void Finish(string outcome, CommandPlan plan, string name, string output, int code = 0)
    {
        Show(outcome, code);
        if (outcome == "Failed") Body.Text = "> " + plan.Display + Environment.NewLine + output;
        App.Log.Add(new(DateTimeOffset.Now, name, plan.Display, string.Format(App.Text("Outcome" + outcome), code), output));
    }

    private void StopClick(object sender, RoutedEventArgs e) => Stop();

    private void CopyClick(object sender, RoutedEventArgs e) =>
        State.Text = App.Text(Ui.TryCopy(Body.Text) ? "Copied" : "CopyFailed");
}
