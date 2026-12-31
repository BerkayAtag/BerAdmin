using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <param name="Percent">The length of the bar.</param>
internal sealed record ResourceRow(string Name, double Percent, string Value);

/// <summary>Processor, memory, disks and network of the connected computer, as they are now and over the last minutes.</summary>
public partial class ResourcePanel : UserControl, IToolPanel
{
    private const int Kept = 150, Listed = 8;
    private readonly List<ResourceReading> readings = [];
    private readonly ResourceMeter meter = new();
    private IConnectedComputer? computer;
    private CancellationTokenSource? active;
    private bool paused;
    private string? problem;

    public ResourcePanel()
    {
        InitializeComponent();
        foreach (var chart in new[] { CpuChart, MemoryChart, DiskChart }) (chart.Maximum, chart.Format, chart.Capacity) = (100, Percent, Kept);
        (NetworkChart.Format, NetworkChart.Capacity) = (Speed, Kept);
        App.LanguageChanged += Render;
    }

    private static CultureInfo Culture => CultureInfo.GetCultureInfo(App.English ? "en-US" : "tr-TR");
    // Turkish puts the sign in front, English behind.
    private static string Percent(double value) => App.English ? value.ToString("0", Culture) + "%" : "%" + value.ToString("0", Culture);
    private static string PerSecond(double bytes) => Ui.Bytes(bytes, Culture) + "/" + App.Text("Second");

    /// <summary>Networks are measured in bits.</summary>
    private static string Speed(double bytes)
    {
        var bits = bytes * 8;
        string[] units = ["bit", "Kbit", "Mbit", "Gbit"];
        var unit = 0;
        for (; bits >= 1000 && unit < units.Length - 1; unit++) bits /= 1000;
        return bits.ToString(bits >= 100 || unit == 0 ? "0" : "0.#", Culture) + " " + units[unit] + "/" + App.Text("Second");
    }

    internal IReadOnlyList<ResourceReading> Readings => readings;

    /// <returns>At once: measuring goes on for as long as the window shows it.</returns>
    internal Task Open(IConnectedComputer next)
    {
        computer = next;
        Render();
        Watch();
        return Task.CompletedTask;
    }

    /// <summary>It only looks.</summary>
    public bool Busy => false;
    public event Action? BusyChanged { add { } remove { } }

    /// <summary>Ends the measuring for good.</summary>
    public void Stop()
    {
        App.LanguageChanged -= Render;
        active?.Cancel();
        active = null;
        computer = null;
    }

    /// <summary>Measures only while somebody is looking, because that work is done by the target.</summary>
    private void ShownChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible) Watch();
        else
        {
            active?.Cancel();
            active = null;
        }
    }

    private async void Watch()
    {
        if (computer is not { } from || active is not null || paused) return;
        using var run = new CancellationTokenSource();
        active = run;
        problem = null;
        Render();
        var began = DateTimeOffset.Now;
        try
        {
            // One run on the target ends after some minutes; the next one goes on.
            while (!run.IsCancellationRequested)
            {
                meter.Restart();
                var answer = await from.FollowAsync(ResourceMeter.Body, ResourceMeter.Budget, new Progress<string>(line => { if (active == run) Take(line); }), run.Token);
                if (answer.Exit != 0) throw new RemoteFailure("ListFailed", answer.Exit ?? 0, answer.Text);
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        catch (Exception e) when (e is RemoteFailure or InventoryNameException or TimeoutException or FormatException or IOException)
        {
            if (active == run) (problem, paused) = (ConnectedComputerExtensions.Explain(e), true);
        }
        if (active == run)
        {
            active = null;
            Render();
        }
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(App.Text("Tool_ResourceMonitor"), from), "", problem ?? string.Format(App.Text("ResourcesWatched"), (int)(DateTimeOffset.Now - began).TotalSeconds), ""));
    }

    private void Take(string line)
    {
        ResourceReading? reading;
        // Something else the target printed; the exit code says later whether that was an error.
        try { reading = meter.Next(line, DateTime.Now); } catch (FormatException) { return; }
        if (reading is null) return;
        readings.Add(reading);
        if (readings.Count > Kept) readings.RemoveAt(0);
        // "Copied" was about the readings until now.
        Copy.SetResourceReference(ContentControl.ContentProperty, "ResourcesCopy");
        Render();
    }

    private void Render()
    {
        var on = computer?.Snapshot.ComputerName ?? "";
        Pause.SetResourceReference(ContentControl.ContentProperty, paused ? "ResourcesResume" : "ResourcesPause");
        State.Text = problem ?? on + " · " + App.Text(paused ? "ResourcesPaused" : readings.Count == 0 ? "ResourcesStarting" : "ResourcesRunning");
        Copy.IsEnabled = readings.Count > 0;
        foreach (var chart in new[] { CpuChart, MemoryChart, DiskChart, NetworkChart }) (chart.Oldest, chart.Newest) = (App.Text("ResourcesOldest"), App.Text("ResourcesNow"));
        var times = readings.Select(r => r.At).ToArray();
        ChartSeries Line(string key, Func<ResourceReading, double> value) => new(App.Text(key), readings.Select(value).ToArray());
        CpuChart.Show([Line("ResourcesCpu", r => r.Cpu)], times);
        MemoryChart.Show([Line("ResourcesMemory", r => r.MemoryPercent)], times);
        DiskChart.Show([Line("ResourcesActive", r => r.DiskPercent)], times);
        NetworkChart.Show([Line("ResourcesReceived", r => r.Received), Line("ResourcesSent", r => r.Sent)], times);

        if (readings.Count == 0)
        {
            foreach (var text in new[] { CpuNow, MemoryNow, DiskNow, NetworkNow }) text.Text = "–";
            foreach (var text in new[] { CpuNote, MemoryNote, DiskNote, NetworkNote }) text.Text = "";
            CoresTitle.Text = App.Text("ResourcesCores");
            foreach (var list in new[] { Cores, TopCpu, TopMemory, Disks, Networks }) list.ItemsSource = null;
            return;
        }
        var now = readings[^1];
        CpuNow.Text = Percent(now.Cpu);
        CpuNote.Text = string.Format(Culture, App.Text("ResourcesCpuNote"), now.Clock / 1000, now.ProcessCount, now.ThreadCount, (int)now.Uptime.TotalDays, now.Uptime.Hours, now.Uptime.Minutes);
        MemoryNow.Text = Percent(now.MemoryPercent);
        MemoryNote.Text = string.Format(App.Text("ResourcesMemoryNote"), Ui.Bytes(now.MemoryUsed, Culture), Ui.Bytes(now.MemoryTotal, Culture), Ui.Bytes(now.Committed, Culture), Ui.Bytes(now.CommitLimit, Culture));
        DiskNow.Text = Percent(now.DiskPercent);
        DiskNote.Text = string.Format(App.Text("ResourcesDiskNote"), PerSecond(now.DiskRead), PerSecond(now.DiskWrite));
        NetworkNow.Text = Speed(now.Received + now.Sent);
        NetworkNote.Text = string.Format(App.Text("ResourcesNetworkNote"), Speed(now.Received), Speed(now.Sent));

        CoresTitle.Text = App.Text("ResourcesCores") + " (" + now.Cores.Length + ")";
        Cores.ItemsSource = now.Cores.Select((use, i) => new ResourceRow(i.ToString(Culture), use, Percent(use))).ToArray();
        ResourceRow Process(ProcessUse p, double percent, string value) => new($"{p.Name} ({p.Id})", percent, value);
        TopCpu.ItemsSource = now.Processes.Take(Listed).Select(p => Process(p, p.Cpu, (App.English ? p.Cpu.ToString("0.0", Culture) + "%" : "%" + p.Cpu.ToString("0.0", Culture)) + " · " + PerSecond(p.Transfer))).ToArray();
        TopMemory.ItemsSource = now.Processes.OrderByDescending(p => p.Memory).Take(Listed).Select(p => Process(p, now.MemoryTotal > 0 ? 100 * p.Memory / now.MemoryTotal : 0, Ui.Bytes(p.Memory, Culture))).ToArray();
        Disks.ItemsSource = now.Disks.Select(d => new ResourceRow(d.Name, d.Used, string.Format(App.Text("ResourcesDiskRow"), Percent(d.Used), PerSecond(d.Read), PerSecond(d.Write)))).ToArray();
        // What a connection can carry is given in bits.
        Networks.ItemsSource = now.Networks.Select(n => new ResourceRow(n.Name, n.Speed > 0 ? Math.Min(100, 100 * 8 * Math.Max(n.Received, n.Sent) / n.Speed) : 0, string.Format(App.Text("ResourcesNetworkNote"), Speed(n.Received), Speed(n.Sent)))).ToArray();
    }

    private void PauseClick(object sender, RoutedEventArgs e)
    {
        paused = !paused;
        if (paused)
        {
            active?.Cancel();
            active = null;
            Render();
        }
        else Watch();
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        string[] headings = ["TimeLocal", "ResourcesCpu", "ResourcesMemory", "ResourcesMemoryGb", "ResourcesDisk", "ResourcesReadMb", "ResourcesWriteMb", "ResourcesReceivedMbit", "ResourcesSentMbit"];
        Copy.SetResourceReference(ContentControl.ContentProperty, Ui.TryCopy(ResourceMeter.Table(readings, headings.Select(App.Text).ToArray(), Culture)) ? "Copied" : "CopyFailed");
    }
}
