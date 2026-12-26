using System.Text;

namespace BerAdmin.Core;

public sealed record LogEntry(DateTimeOffset At, string Title, string Command, string Outcome, string Output);

/// <summary>What was run in this window, kept in memory only until the user saves or closes it.</summary>
public sealed class SessionLog
{
    public const int MaxEntries = 100;
    public const int MaxOutput = 100_000;
    private readonly List<LogEntry> entries = [];
    public IReadOnlyList<LogEntry> Entries => entries;
    public event Action? Changed;

    public void Add(LogEntry entry)
    {
        entries.Add(entry with { Output = Trim(entry.Output) });
        if (entries.Count > MaxEntries) entries.RemoveAt(0);
        Changed?.Invoke();
    }

    public void Clear()
    {
        entries.Clear();
        Changed?.Invoke();
    }

    public static string Trim(string output) =>
        output.Length <= MaxOutput ? output : output[..MaxOutput] + Environment.NewLine + "[…]";

    public string ToReport(string heading, DateTimeOffset now)
    {
        var text = new StringBuilder().AppendLine(heading).AppendLine(now.ToString("yyyy-MM-dd HH:mm zzz"));
        foreach (var e in entries)
        {
            text.AppendLine().AppendLine(new string('-', 60))
                .AppendLine($"{e.At:HH:mm:ss}  {e.Title}  [{e.Outcome}]");
            if (e.Command.Length > 0) text.AppendLine("> " + e.Command);
            if (e.Output.Length > 0) text.AppendLine(e.Output.TrimEnd());
        }
        return text.ToString();
    }
}
