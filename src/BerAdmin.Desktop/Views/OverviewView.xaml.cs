using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

public partial class OverviewView : UserControl
{
    private HealthSnapshot? snapshot;
    private IConnectedComputer? computer;
    private CancellationTokenSource? active;
    public event Action<string>? ScenarioRequested;

    public OverviewView()
    {
        InitializeComponent();
        foreach (var scenario in Toolbox.Scenarios)
        {
            var button = Ui.Button("Scn_" + scenario.Id, (_, _) => ScenarioRequested?.Invoke(scenario.Id));
            button.Margin = new Thickness(0, 0, 8, 8);
            Scenarios.Children.Add(button);
        }
        App.LanguageChanged += Render;
    }

    internal void Attach(IConnectedComputer? next)
    {
        computer = next;
        Note.Visibility = Visibility.Collapsed;
        Help.SetResourceReference(TextBlock.TextProperty, next is null or { IsHere: true } ? "OverviewHelp" : "OverviewHelpRemote");
        if (next is null) { ReadLocal(); return; }
        snapshot = next.Snapshot;
        Render();
    }

    public void Stop()
    {
        active?.Cancel();
        active = null;
        Refresh.IsEnabled = true;
    }

    private async Task ReadRemoteAsync(IConnectedComputer from)
    {
        if (active is not null) return;
        using var run = new CancellationTokenSource();
        active = run;
        Refresh.IsEnabled = false;
        Say(App.Text("StepRead"));
        try
        {
            var read = await from.RefreshAsync(run.Token);
            if (active != run) return;
            snapshot = read;
            Note.Visibility = Visibility.Collapsed;
            Render();
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        catch (Exception e) when (e is RemoteFailure or InventoryNameException or TimeoutException or IOException)
        {
            if (active == run) Say(ConnectedComputerExtensions.Explain(e));
        }
        finally { if (active == run) { active = null; Refresh.IsEnabled = true; } }
    }

    private void Say(string text)
    {
        Note.Text = text;
        Note.Visibility = Visibility.Visible;
    }

    private void ReadLocal()
    {
        try { snapshot = HealthCollector.Collect(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            Say(App.Text("OverviewFailed") + " " + e.Message);
            return;
        }
        Note.Visibility = Visibility.Collapsed;
        Render();
    }

    private static string Size(ulong bytes) =>
        (bytes / 1073741824d).ToString("N1", CultureInfo.GetCultureInfo(App.English ? "en-US" : "tr-TR")) + " GB";

    private static string Uptime(TimeSpan time) => string.Format(App.Text("UptimeValue"), (int)time.TotalDays, time.Hours);

    private IEnumerable<(string Label, string Value)> Values(HealthSnapshot s) =>
    [
        ("StatComputer", s.ComputerName),
        ("StatWindows", s.Windows),
        ("StatUser", computer is null ? Environment.UserDomainName + "\\" + Environment.UserName : s.User.Length > 0 ? s.User : App.Text("NobodySignedIn")),
        ("StatUptime", Uptime(s.Uptime)),
        ("StatMemory", string.Format(App.Text("MemoryValue"), Size(s.MemoryFree), Size(s.MemoryTotal))),
        // The findings below mention a pending restart as well.
        s.Model.Length > 0 ? ("StatModel", s.Model) : ("StatReboot", App.Text(s.RebootPending ? "Yes" : "No"))
    ];

    private void Render()
    {
        if (snapshot is not {} data) return;
        Stats.Children.Clear();
        foreach (var (label, value) in Values(data))
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.Text(label, "Caption"));
            panel.Children.Add(new TextBlock
            {
                Text = value, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });
            var card = Ui.Panel(panel);
            card.Margin = new Thickness(0, 0, 14, 14);
            Stats.Children.Add(card);
        }

        Findings.Children.Clear();
        foreach (var finding in HealthRules.Assess(data))
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var dot = new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Margin = new Thickness(0, 4, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, finding.Severity switch
            {
                Severity.Critical => "Bad", Severity.Warning => "Warn", _ => "Good"
            });
            row.Children.Add(dot);
            row.Children.Add(new TextBlock { Text = string.Format(App.Text(finding.Key), finding.Argument), TextWrapping = TextWrapping.Wrap });
            Findings.Children.Add(row);
        }

        Disks.Children.Clear();
        foreach (var disk in data.Disks.Where(d => d.SizeBytes > 0))
        {
            var used = 100d * (disk.SizeBytes - disk.FreeBytes) / disk.SizeBytes;
            var header = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var free = new TextBlock { Text = string.Format(App.Text("DiskValue"), Size(disk.FreeBytes), Size(disk.SizeBytes)) };
            free.SetResourceReference(StyleProperty, "Caption");
            DockPanel.SetDock(free, Dock.Right);
            header.Children.Add(free);
            header.Children.Add(new TextBlock { Text = disk.Name, FontWeight = FontWeights.SemiBold });
            Disks.Children.Add(header);
            var bar = new ProgressBar { Maximum = 100, Value = used, Margin = new Thickness(0, 0, 0, 8) };
            bar.SetResourceReference(ForegroundProperty, used > 95 ? "Bad" : used > 85 ? "Warn" : "Good");
            System.Windows.Automation.AutomationProperties.SetName(bar, disk.Name);
            Disks.Children.Add(bar);
        }
    }

    private async void RefreshClick(object sender, RoutedEventArgs e)
    {
        if (computer is { } from) await ReadRemoteAsync(from);
        else ReadLocal();
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        if (snapshot is not {} data) return;
        var lines = Values(data).Select(v => App.Text(v.Label) + ": " + v.Value)
            .Concat(data.Disks.Select(d => d.Name + " " + string.Format(App.Text("DiskValue"), Size(d.FreeBytes), Size(d.SizeBytes))))
            .Concat(HealthRules.Assess(data).Select(f => "- " + string.Format(App.Text(f.Key), f.Argument)));
        Say(App.Text(Ui.TryCopy(string.Join(Environment.NewLine, lines)) ? "Copied" : "CopyFailed"));
    }
}
