// A connected computer that exists only here, so that every page can be drawn and pressed without a network.
using System.Net;
using System.Text.Json;
using BerAdmin.Core;
using BerAdmin.Desktop;

internal sealed class FakeComputer : IConnectedComputer
{
    internal const string Name = "PC-0427";
    private static readonly HealthSnapshot State = new(Name, "Microsoft Windows 11 Pro 24H2 (26100)", new TimeSpan(23, 4, 0, 0),
        17_179_869_184, 6_227_702_579, [new("C:", 511_101_108_224, 41_875_931_136), new("D:", 1_000_202_039_296, 612_032_839_680)], true,
        @"ATOLYE\ayse.yilmaz", "Dell Inc. · Latitude 5450 · 7QK2M14");

    public InventoryEndpoint Endpoint { get; init; } = new("pc-0427.atolye.example", IPAddress.Parse("10.20.4.27"));
    public string AccountName { get; init; } = "Atölye yönetici";
    public string Route => "PsExec";
    public HealthSnapshot Snapshot => State;

    internal List<string> Bodies { get; } = [];
    internal List<HandoffKind> Opened { get; } = [];
    internal bool Disposed { get; private set; }
    /// <summary>Set to hold answers back until it completes.</summary>
    internal TaskCompletionSource? Hold { get; set; }
    internal Exception? Fail { get; set; }
    internal int Canceled { get; private set; }

    public Task<HealthSnapshot> RefreshAsync(CancellationToken cancellation) => Task.FromResult(State with { RebootPending = false });

    public Task OpenAsync(HandoffKind kind, CancellationToken cancellation)
    {
        Opened.Add(kind);
        return Fail is null ? Task.CompletedTask : Task.FromException(Fail);
    }

    public async Task<RemoteAnswer> RunAsync(string body, TimeSpan budget, CancellationToken cancellation, bool unicode, bool progress, IProgress<string>? live)
    {
        if (Disposed) throw new ObjectDisposedException(Name);
        Bodies.Add(body);
        live?.Report("half of the answer");
        try { if (Hold is { } hold) await hold.Task.WaitAsync(cancellation); }
        catch (OperationCanceledException) { Canceled++; throw; }
        await Task.Delay(50, cancellation);
        if (Fail is not null) throw Fail;
        return new(TargetLists.All.FirstOrDefault(l => l.Body == body) is { } list ? list == TargetLists.Applications ? Applications() : Rows(list)
            : body == Toolbox.Command("IpConfig").TargetBody ? Network : "Command output of " + Name, 0);
    }

    public void Dispose() => Disposed = true;

    private static string Applications()
    {
        static object App(string name, string version, string publisher, string installed, int size, string scope, string uninstall, bool hidden = false) =>
            new { Name = name, Version = version, Publisher = publisher, Installed = installed, Size = size.ToString(), Scope = scope, Uninstall = uninstall, Hidden = hidden };
        return JsonSerializer.Serialize(new { Machine = Name, Apps = new[]
        {
            App("Google Chrome", "143.0.7499.110", "Google LLC", "20261218", 0, "64 bit", "MsiExec.exe /X{2D0C6C1F-0B6B-3E0B-9E1D-8A5B1C2D3E4F}"),
            App("7-Zip 26.01 (x64)", "26.01", "Igor Pavlov", "20261103", 5938, "64 bit", "\"C:\\Program Files\\7-Zip\\Uninstall.exe\""),
            App("Adobe Acrobat (64-bit)", "25.001.20997", "Adobe", "20261209", 1289216, "64 bit", "MsiExec.exe /I{AC76BA86-1033-FF00-7760-BC15014EA700}"),
            App("Microsoft Edge", "143.0.3650.96", "Microsoft Corporation", "20261220", 0, "32 bit", "\"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\143.0.3650.96\\Installer\\setup.exe\" --uninstall --system-level"),
            App("Microsoft Visual C++ 2015-2022 Redistributable (x64)", "14.44.35211", "Microsoft Corporation", "20260914", 21094, "32 bit", "\"C:\\ProgramData\\Package Cache\\{d8bbe9f9}\\VC_redist.x64.exe\" /uninstall"),
            App("Notepad++ (64-bit x64)", "8.9.1", "Notepad++ Team", "20261027", 16384, "64 bit", "\"C:\\Program Files\\Notepad++\\uninstall.exe\""),
            App("Visual Studio Code (User)", "1.107.1", "Microsoft Corporation", "20261215", 430080, "ATOLYE\\ayse.yilmaz", "\"C:\\Users\\ayse.yilmaz\\AppData\\Local\\Programs\\Microsoft VS Code\\unins000.exe\""),
            App("Microsoft Visual C++ 2022 X64 Minimum Runtime", "14.44.35211", "Microsoft Corporation", "20260914", 2048, "64 bit", "MsiExec.exe /I{86AB2CC9}", hidden: true)
        } });
    }

    private static string Rows(TargetList list) => JsonSerializer.Serialize(new { Machine = Name, Rows = list.Id == "Processes" ? new[]
        {
            new[] { "chrome", "9120", "812.4", "1204.6", @"ATOLYE\ayse.yilmaz", "2026-12-28 08:41", @"C:\Program Files\Google\Chrome\Application\chrome.exe" },
            ["OUTLOOK", "7044", "402.9", "388.1", @"ATOLYE\ayse.yilmaz", "2026-12-28 08:39", @"C:\Program Files\Microsoft Office\root\Office16\OUTLOOK.EXE"],
            ["MsMpEng", "3312", "268.0", "5121.7", @"NT AUTHORITY\SYSTEM", "2026-12-05 09:02", ""],
            ["explorer", "5880", "141.2", "96.3", @"ATOLYE\ayse.yilmaz", "2026-12-28 08:36", @"C:\Windows\explorer.exe"]
        } : Enumerable.Range(1, 3).Select(row => list.Columns.Select(c => c.Number ? (row * 7).ToString() : c.Key + " " + row).ToArray()).ToArray() });

    private const string Network = """
        Windows IP Configuration

           Host Name . . . . . . . . . . . . : PC-0427
           Primary Dns Suffix  . . . . . . . : atolye.example
           Node Type . . . . . . . . . . . . : Hybrid
           DNS Suffix Search List. . . . . . : atolye.example

        Ethernet adapter Ethernet:

           Description . . . . . . . . . . . : Intel(R) Ethernet Connection (18) I219-LM
           Physical Address. . . . . . . . . : 8C-47-BE-12-6A-F0
           DHCP Enabled. . . . . . . . . . . : Yes
           IPv4 Address. . . . . . . . . . . : 10.20.4.27(Preferred)
           Subnet Mask . . . . . . . . . . . : 255.255.255.0
           Default Gateway . . . . . . . . . : 10.20.4.1
           DHCP Server . . . . . . . . . . . : 10.20.0.10
           DNS Servers . . . . . . . . . . . : 10.20.0.10
                                               10.20.0.11
        """;
}
