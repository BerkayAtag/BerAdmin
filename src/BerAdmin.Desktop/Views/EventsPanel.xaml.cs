using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <param name="Count">How many entries it holds; null before the target has said so.</param>
internal sealed record EventLogChoice(string Name, string Label, decimal? Count)
{
    public string Shown => Label + (Count is { } count ? $" ({count.ToString("#,0", CultureInfo.GetCultureInfo(App.English ? "en-US" : "tr-TR"))})" : "");
}

internal sealed record EventFilter<T>(T Value, string Name);

/// <summary>Any event log of the connected computer, with the entries that matter first.</summary>
public partial class EventsPanel : UserControl, IToolPanel
{
    /// <summary>What Windows calls Windows logs. They are there on every computer, so nobody has to wait for the list of all.</summary>
    private static readonly string[] Main = ["System", "Application", "Security", "Setup"];
    private readonly CancellationTokenSource gone = new();
    private IConnectedComputer? computer;
    private EventLogChoice[] logs = [];
    private bool filling;

    public EventsPanel()
    {
        InitializeComponent();
        App.LanguageChanged += Fill;
    }

    /// <summary>For checks: the entries that were asked for last have been read.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    internal async Task OpenAsync(IConnectedComputer on)
    {
        computer = on;
        logs = Main.Select(name => new EventLogChoice(name, name, null)).ToArray();
        Fill();
        await Read();
        try
        {
            var all = await on.ReadAsync(TargetLists.EventLogs, gone.Token);
            string Column(ListRow row, string key) => Convert.ToString(row[Array.FindIndex(TargetLists.EventLogs.Columns, c => c.Key == key)]) ?? "";
            var found = all.Rows.Select(r => new EventLogChoice(Column(r, "EventLog"), Column(r, "EventLog"), r[Array.FindIndex(TargetLists.EventLogs.Columns, c => c.Key == "EventCount")] as decimal?)).ToArray();
            logs = [.. Main.Select(name => found.FirstOrDefault(f => f.Name == name) ?? new(name, name, null)), .. found.Where(f => !Main.Contains(f.Name) && f.Count > 0).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)];
            Note.Text = "";
            Fill();
        }
        catch (OperationCanceledException) { }
        // The four main logs can still be chosen.
        catch (Exception e) when (ConnectedComputerExtensions.IsExpected(e)) { Note.Text = App.Text("EventLogsFailed") + " " + ConnectedComputerExtensions.Explain(e); }
    }

    public bool Busy => List.Busy;
    public event Action? BusyChanged { add => List.BusyChanged += value; remove => List.BusyChanged -= value; }

    public void Stop()
    {
        App.LanguageChanged -= Fill;
        gone.Cancel();
        List.Stop();
    }

    /// <summary>The same choice again, in the language of now and with what is known by now.</summary>
    private void Fill()
    {
        filling = true;
        var (log, kind, period) = ((Log.SelectedItem as EventLogChoice)?.Name ?? Main[0], Kind.SelectedIndex, Period.SelectedIndex);
        Log.ItemsSource = logs.Select(l => Array.IndexOf(Main, l.Name) >= 0 ? l with { Label = App.Text("EventLog_" + l.Name) } : l).ToArray();
        Log.SelectedItem = Log.Items.OfType<EventLogChoice>().FirstOrDefault(l => l.Name == log);
        Kind.ItemsSource = Enum.GetValues<EventKind>().Select(k => new EventFilter<EventKind>(k, App.Text("Events_" + k))).ToArray();
        Kind.SelectedIndex = Math.Max(0, kind);
        Period.ItemsSource = new[] { 1, 24, 168, 720, 0 }.Select(h => new EventFilter<int>(h, App.Text("EventHours_" + h))).ToArray();
        Period.SelectedIndex = period < 0 ? 2 : period;
        filling = false;
    }

    /// <summary>Chooses a log, for checks and for the first look.</summary>
    internal Task Show(string log, EventKind kind, int hours)
    {
        filling = true;
        Log.SelectedItem = Log.Items.OfType<EventLogChoice>().First(l => l.Name == log);
        Kind.SelectedItem = Kind.Items.OfType<EventFilter<EventKind>>().First(k => k.Value == kind);
        Period.SelectedItem = Period.Items.OfType<EventFilter<int>>().First(p => p.Value == hours);
        filling = false;
        return Read();
    }

    private Task Read()
    {
        if (computer is null || Log.SelectedItem is not EventLogChoice log || Kind.SelectedItem is not EventFilter<EventKind> kind || Period.SelectedItem is not EventFilter<int> period) return Task.CompletedTask;
        return Reading = List.OpenAsync(computer, "Tool_EventViewer", TargetLists.Events(log.Name, kind.Value, period.Value));
    }

    private void FilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (filling) return;
        // The security log knows no errors, only what was allowed and what was refused.
        if (sender == Log && Log.SelectedItem is EventLogChoice log && Kind.SelectedItem is EventFilter<EventKind> kind && log.Name == "Security" != (kind.Value == EventKind.AuditFailures) && kind.Value != EventKind.All)
        {
            filling = true;
            Kind.SelectedIndex = (int)(log.Name == "Security" ? EventKind.AuditFailures : EventKind.Problems);
            filling = false;
        }
        _ = Read();
    }
}
