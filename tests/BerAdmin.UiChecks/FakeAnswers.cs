// What the computer in FakeComputer.cs answers. Everything here is made up, in the form in which a real target sends it.
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using BerAdmin.Core;

internal static class FakeAnswers
{
    private const string Name = FakeComputer.Name;

    /// <summary>A script as an administrator writes one. It is on the pictures.</summary>
    internal const string Script = """"
        # Durmuş hizmetleri bulur ve yeniden başlatır.
        param([string]$Sunucu = $env:COMPUTERNAME)

        $durmus = Get-Service | Where-Object { $_.StartType -eq 'Automatic' -and $_.Status -ne 'Running' }
        $durmus | Format-Table Status, Name, DisplayName -AutoSize

        foreach ($hizmet in $durmus) {
            Write-Host "Başlatılıyor: $($hizmet.DisplayName)" -ForegroundColor Cyan
            Start-Service $hizmet.Name
        }

        if ((Get-Service 'Spooler').Status -eq 'Running') {
            Write-Host "$Sunucu yazdırmaya hazır." -ForegroundColor Green
        } else {
            Write-Warning 'Yazdırma biriktiricisi hâlâ çalışmıyor.'
        }
        """";

    /// <summary>What a computer prints for a script, line by line, with the signs of <see cref="UserScript"/>.</summary>
    internal static IEnumerable<string> Printed(string script)
    {
        static string Sign(char kind, string text) => "\u0001" + kind + text;
        if (script.Contains("flood")) return Enumerable.Range(1, 60_000).Select(i => Sign(' ', "satır " + i));
        if (script.Contains("Clear-Host")) return [Sign(' ', "önce"), Sign('C', ""), Sign(' ', "sonra")];
        if (!script.Contains("Start-Service")) return [Sign(' ', "tek satır")];
        return
        [
            Sign(' ', ""),
            Sign(' ', " Status Name       DisplayName"),
            Sign(' ', " ------ ----       -----------"),
            Sign(' ', "Stopped edgeupdate Microsoft Edge Update Service (edgeupdate)"),
            Sign(' ', "Stopped Spooler    Print Spooler"),
            Sign(' ', ""),
            Sign(' ', ""),
            Sign('l', "Başlatılıyor: Microsoft Edge Update Service (edgeupdate)"),
            Sign('!', "Start-Service : Service 'Microsoft Edge Update Service (edgeupdate)' cannot be started due to the following error: Cannot"),
            Sign('.', "start service edgeupdate on computer '.'."),
            Sign('.', "At line:9 char:5"),
            Sign('.', "+     Start-Service $hizmet.Name"),
            Sign('.', "+     ~~~~~~~~~~~~~~~~~~~~~~~~~~"),
            Sign('.', "    + CategoryInfo          : OpenError: (System.ServiceProcess.ServiceController:ServiceController) [Start-Service]"),
            Sign('.', "    + FullyQualifiedErrorId : CouldNotStartService,Microsoft.PowerShell.Commands.StartServiceCommand"),
            Sign('l', "Başlatılıyor: Print Spooler"),
            Sign('?', "Hizmet 'Print Spooler' başlatılıyor…"),
            Sign('k', Name + " yazdırmaya hazır.")
        ];
    }

    /// <param name="blind">The account does not see whose processes are running.</param>
    internal static string Of(TargetList list, bool blind = false) => list.Id switch
    {
        "Applications" => Applications(),
        "ComputerPolicies" => Policies(computer: true, users: false),
        "UserPolicies" => Policies(computer: false, users: true),
        "PolicyObjects" => Policies(computer: true, users: true),
        "Processes" => JsonSerializer.Serialize(new { Machine = Name, Rows = Rows(list).Select(r => blind ? [.. r[..4], "", .. r[5..]] : r) }),
        _ => JsonSerializer.Serialize(new { Machine = Name, Rows = Rows(list) })
    };

    private static string[][] Rows(TargetList list) => list.Id switch
    {
        "Processes" =>
        [
            ["chrome", "9120", "812.4", "1204.6", @"ATOLYE\ayse.yilmaz", "2026-12-28 08:41", @"C:\Program Files\Google\Chrome\Application\chrome.exe", "\"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe\" --profile-directory=Default", "5880", "2", "41", "1822", "Google Chrome", "143.0.7499.110", "Google LLC"],
            ["chrome", "9204", "233.7", "311.2", @"ATOLYE\ayse.yilmaz", "2026-12-28 08:42", @"C:\Program Files\Google\Chrome\Application\chrome.exe", "\"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe\" --type=renderer", "9120", "2", "24", "604", "Google Chrome", "143.0.7499.110", "Google LLC"],
            ["OUTLOOK", "7044", "402.9", "388.1", @"ATOLYE\ayse.yilmaz", "2026-12-28 08:39", @"C:\Program Files\Microsoft Office\root\Office16\OUTLOOK.EXE", "\"C:\\Program Files\\Microsoft Office\\root\\Office16\\OUTLOOK.EXE\"", "5880", "2", "78", "3904", "Microsoft Outlook", "16.0.19426.20170", "Microsoft Corporation"],
            ["MsMpEng", "3312", "268.0", "5121.7", @"NT AUTHORITY\SYSTEM", "2026-12-05 09:02", "", "", "844", "0", "39", "1108", "", "", ""],
            ["lsass", "868", "38.6", "412.5", @"NT AUTHORITY\SYSTEM", "2026-12-05 09:01", @"C:\Windows\System32\lsass.exe", @"C:\Windows\system32\lsass.exe", "712", "0", "12", "2207", "Local Security Authority Process", "10.0.26100.7462", "Microsoft Corporation"],
            ["explorer", "5880", "141.2", "96.3", @"ATOLYE\ayse.yilmaz", "2026-12-28 08:36", @"C:\Windows\explorer.exe", @"C:\Windows\Explorer.EXE", "5512", "2", "64", "2710", "Windows Explorer", "10.0.26100.7462", "Microsoft Corporation"]
        ],
        "Devices" =>
        [
            ["Realtek USB GbE Family Controller", "Net", "10", "Realtek", "1156.19.20.1217", "2025-12-17", "rtux64w10", @"USB\VID_0BDA&PID_8153\000001", "Realtek", "oem42.inf", "Error", @"USB\VID_0BDA&PID_8153&REV_3000, USB\VID_0BDA&PID_8153", @"USB\Class_FF&SubClass_FF, USB\Class_FF", "{4d36e972-e325-11ce-bfc1-08002be10318}"],
            ["Intel(R) Core(TM) Ultra 7 155U", "Processor", "0", "Intel", "10.0.26100.1150", "2009-04-21", "intelppm", @"ACPI\GENUINEINTEL_-_INTEL64_FAMILY_6_MODEL_170\0", "Microsoft", "cpu.inf", "OK", @"ACPI\GenuineIntel_-_Intel64_Family_6_Model_170", @"ACPI\Processor", "{50127dc3-0f36-415e-a6cc-4cb3be910b65}"],
            ["Intel(R) Ethernet Connection (18) I219-LM", "Net", "0", "Intel", "12.19.2.65", "2025-03-06", "e1dexpress", @"PCI\VEN_8086&DEV_550A&SUBSYS_0C7E1028&REV_20\3&11583659&0&FE", "Intel", "oem17.inf", "OK", @"PCI\VEN_8086&DEV_550A&SUBSYS_0C7E1028&REV_20, PCI\VEN_8086&DEV_550A&SUBSYS_0C7E1028", @"PCI\VEN_8086&DEV_550A&REV_20, PCI\CC_0200", "{4d36e972-e325-11ce-bfc1-08002be10318}"],
            ["Intel(R) Graphics", "Display", "0", "Intel Corporation", "32.0.101.8250", "2025-10-30", "igfxn", @"PCI\VEN_8086&DEV_7D45&SUBSYS_0C7E1028&REV_08\3&11583659&0&10", "Intel Corporation", "oem8.inf", "OK", @"PCI\VEN_8086&DEV_7D45&SUBSYS_0C7E1028&REV_08", @"PCI\CC_0300", "{4d36e968-e325-11ce-bfc1-08002be10318}"],
            ["NVMe PM9B1 Samsung 512GB", "DiskDrive", "0", "(Standard disk drives)", "10.0.26100.1150", "2006-06-21", "disk", @"SCSI\DISK&VEN_NVME&PROD_PM9B1_SAMSUNG_51\5&2B1FEE51&0&000000", "Microsoft", "disk.inf", "OK", @"SCSI\DiskNVMe____PM9B1_Samsung_51", @"SCSI\Disk, SCSI\RAW", "{4d36e967-e325-11ce-bfc1-08002be10318}"]
        ],
        "Certificates" =>
        [
            ["CN=pc-0427.atolye.example", "CN=ATOLYE Sertifika Yetkilisi, DC=atolye, DC=example", "2027-04-02 10:14", "93", "True", "My", "5F1B0C7A93D24E8866A1C3F0B27D9E4418AC6D02", "", "pc-0427.atolye.example, PC-0427", "2026-04-02 10:14", "1A0000004C9D2E7F", "Client Authentication (1.3.6.1.5.5.7.3.2), Server Authentication (1.3.6.1.5.5.7.3.1)", "sha256RSA", "RSA 2048"],
            ["CN=ATOLYE Sertifika Yetkilisi, DC=atolye, DC=example", "CN=ATOLYE Sertifika Yetkilisi, DC=atolye, DC=example", "2036-01-19 12:00", "3307", "False", "Root", "91CE04AA2F6D7B380E5C11D8A7F09B4C62E37D15", "ATOLYE kök", "", "2026-01-19 11:50", "2B7C10D94F", "", "sha256RSA", "RSA 4096"],
            ["CN=DigiCert Global Root G2, OU=www.digicert.com, O=DigiCert Inc, C=US", "CN=DigiCert Global Root G2, OU=www.digicert.com, O=DigiCert Inc, C=US", "2038-01-15 15:00", "4034", "False", "Root", "DF3C24F9BFD666761B268073FE06D1CC8D4F82A4", "DigiCert Global Root G2", "", "2013-08-01 15:00", "033AF1E6A711A9A0BB2864B11D09FAE5", "", "sha256RSA", "RSA 2048"]
        ],
        "System" =>
        [
            ["Computer", Name], ["Domain / workgroup", "atolye.example"], ["Domain member", "True"], ["Signed-in user", @"ATOLYE\ayse.yilmaz"], ["Windows", "Microsoft Windows 11 Pro 24H2"], ["Build", "26100.7462"],
            ["Manufacturer", "Dell Inc."], ["Model", "Latitude 5450"], ["Serial number", "7QK2M14"], ["Processor", "Intel(R) Core(TM) Ultra 7 155U"], ["Memory (GB)", "16"]
        ],
        "Services" =>
        [
            ["DHCP Client", "Dhcp", "Running", "Auto", @"NT Authority\LocalService", "1588", "Registers and updates IP addresses and DNS records for this computer.", @"C:\Windows\system32\svchost.exe -k LocalServiceNetworkRestricted -p", "Share Process", "False", "0"],
            ["Print Spooler", "Spooler", "Running", "Auto", "LocalSystem", "3140", "This service spools print jobs and handles interaction with the printer.", @"C:\Windows\System32\spoolsv.exe", "Own Process", "False", "0"],
            ["Remote Registry", "RemoteRegistry", "Stopped", "Disabled", @"NT AUTHORITY\LocalService", "0", "Enables remote users to modify registry settings on this computer.", @"C:\Windows\system32\svchost.exe -k localService -p", "Share Process", "False", "1077"],
            ["Server", "LanmanServer", "Running", "Auto", "LocalSystem", "2904", "Supports file, print, and named-pipe sharing over the network for this computer.", @"C:\Windows\System32\svchost.exe -k smbsvcs -p", "Share Process", "False", "0"],
            ["Windows Time", "W32Time", "Stopped", "Manual", @"NT AUTHORITY\LocalService", "0", "Maintains date and time synchronization.", @"C:\Windows\system32\svchost.exe -k LocalService", "Share Process", "False", "0"],
            ["Windows Update", "wuauserv", "Stopped", "Manual", "LocalSystem", "0", "Enables the detection, download, and installation of updates for Windows and other programs.", @"C:\Windows\system32\svchost.exe -k netsvcs -p", "Share Process", "False", "0"]
        ],
        "Tasks" =>
        [
            ["Yedek al", @"\Atölye", "Ready", "2026-12-28 18:00", "2026-12-29 18:00", "0x0", "SYSTEM", @"C:\Kurulum\yedek.cmd", "Daily 2026-01-05T18:00:00", "Belgeleri D sürücüsüne yedekler.", @"ATOLYE\destek.admin", "Highest", "0"],
            ["ScheduledDefrag", @"\Microsoft\Windows\Defrag", "Ready", "2026-12-24 03:12", "", "0x0", "SYSTEM", @"%windir%\system32\defrag.exe -c -h -o", "", "This task optimizes local storage drives.", "Microsoft Corporation", "Highest", "0"],
            ["Backup Scan", @"\Microsoft\Windows\UpdateOrchestrator", "Running", "2026-12-28 09:00", "2026-12-29 09:00", "0x41301", "SYSTEM", @"%systemroot%\system32\usoclient.exe StartScan", "Daily 2026-12-01T09:00:00", "", "Microsoft Corporation", "Limited", "0"],
            ["ProgramDataUpdater", @"\Microsoft\Windows\Application Experience", "Disabled", "", "", "0x41303", "SYSTEM", @"%windir%\system32\compattelrunner.exe", "", "", "Microsoft Corporation", "Limited", "0"]
        ],
        "Firewall" =>
        [
            ["File and Printer Sharing (SMB-In)", "In", "Allow", "True", "TCP", "445", "*", "Domain, Private", "System", "Inbound rule for File and Printer Sharing.", "*", "*", "", "All", "File and Printer Sharing"],
            ["Atölye Kamera", "In", "Allow", "True", "TCP", "8554", "10.20.0.0/255.255.0.0", "Domain", @"C:\Program Files\Kamera\kamera.exe", "", "*", "*", "", "All", ""],
            ["Core Networking - DNS (UDP-Out)", "Out", "Allow", "True", "UDP", "*", "*", "Domain, Private, Public", @"C:\Windows\system32\svchost.exe", "", "53", "*", "dnscache", "All", "Core Networking"],
            ["Remote Desktop - User Mode (TCP-In)", "In", "Allow", "False", "TCP", "3389", "*", "Domain, Private, Public", @"C:\Windows\system32\svchost.exe", "", "*", "*", "termservice", "All", "Remote Desktop"]
        ],
        "EventLogs" =>
        [
            ["Application", "18422", "2026-12-28 15:41", "20.1", "20", "Circular", "True", @"%SystemRoot%\System32\Winevt\Logs\Application.evtx"],
            ["Microsoft-Windows-PrintService/Admin", "14", "2026-12-22 14:12", "1", "1", "Circular", "True", @"%SystemRoot%\System32\Winevt\Logs\Microsoft-Windows-PrintService%4Admin.evtx"],
            ["Microsoft-Windows-TaskScheduler/Maintenance", "61", "2026-12-28 03:10", "1", "10", "Circular", "True", @"%SystemRoot%\System32\Winevt\Logs\Microsoft-Windows-TaskScheduler%4Maintenance.evtx"],
            ["Security", "31204", "2026-12-28 15:43", "20.1", "20", "Circular", "True", @"%SystemRoot%\System32\Winevt\Logs\Security.evtx"],
            ["System", "24031", "2026-12-28 15:43", "20.1", "20", "Circular", "True", @"%SystemRoot%\System32\Winevt\Logs\System.evtx"]
        ],
        "Users" =>
        [
            ["Administrator", "", "False", "False", "", "2026-04-02 10:20", "", "Built-in account for administering the computer/domain", "", "True", "True", "Local", "S-1-5-21-1004336348-1177238915-682003330-500"],
            ["atolye.yerel", "Atölye yerel yönetici", "True", "False", "2026-12-21 09:04", "2026-10-01 08:00", "", "Etki alanına ulaşılamadığında", "", "True", "True", "Local", "S-1-5-21-1004336348-1177238915-682003330-1001"],
            ["kiosk", "Danışma ekranı", "True", "True", "2026-12-28 08:11", "2026-06-15 13:30", "2027-03-15 13:30", "", "", "True", "False", "Local", "S-1-5-21-1004336348-1177238915-682003330-1002"],
            ["Guest", "", "False", "False", "", "", "", "Built-in account for guest access to the computer/domain", "", "False", "False", "Local", "S-1-5-21-1004336348-1177238915-682003330-501"]
        ],
        "Groups" =>
        [
            ["Administrators", "3", @"PC-0427\Administrator, PC-0427\atolye.yerel, ATOLYE\Destek", "Administrators have complete and unrestricted access to the computer/domain", "S-1-5-32-544"],
            ["Guests", "1", @"PC-0427\Guest", "Guests have the same access as members of the Users group by default", "S-1-5-32-546"],
            ["Remote Desktop Users", "0", "", "Members in this group are granted the right to logon remotely", "S-1-5-32-555"],
            ["Users", "2", @"NT AUTHORITY\Authenticated Users, ATOLYE\Domain Users", "Users are prevented from making accidental or intentional system-wide changes", "S-1-5-32-545"]
        ],
        "Shares" =>
        [
            ["ADMIN$", @"C:\Windows", "Remote Admin", "1", "", "Special", "Manual", "Unrestricted", "False"],
            ["C$", @"C:\", "Default share", "0", "", "Special", "Manual", "Unrestricted", "False"],
            ["Tarama", @"D:\Tarama", "Tarayıcının klasörü", "2", @"ATOLYE\Domain Users: Change", "FileSystemDirectory", "Manual", "AccessBased", "False"]
        ],
        "ShareSessions" => [[@"ATOLYE\mehmet.kaya", @"\\10.20.4.31", "2", "5400", "35", "3.1.1", "1443109013"], [@"ATOLYE\destek.admin", @"\\10.20.1.8", "1", "60", "0", "3.1.1", "1443109045"]],
        "OpenFiles" => [[@"D:\Tarama\2026-12\fatura-1187.pdf", @"ATOLYE\mehmet.kaya", @"\\10.20.4.31", "0", @"2026-12\fatura-1187.pdf", "1744830465", "1443109013"]],
        "Memory" => [["DIMM A", "16", "DDR5", "5600", "SK Hynix", "HMCG78AGBSA092N", "2B7C10D9", "BANK 0", "SODIMM", "5600"]],
        "Displays" => [["Intel(R) Graphics", "1920 x 1200, 60 Hz", "32.0.101.8250", "2025-10-30", "OK", @"PCI\VEN_8086&DEV_7D45&SUBSYS_0C7E1028&REV_08\3&11583659&0&10", "Intel Corporation", "oem8.inf"]],
        "Printers" =>
        [
            [@"\\srv-yazici\Kat2-Renkli", "HP Color LaserJet MFP M480 PCL-6", @"\\srv-yazici\Kat2-Renkli", "1", "True", "False", "False", "", "2. kat", ""],
            ["Microsoft Print to PDF", "Microsoft Print To PDF", "PORTPROMPT:", "0", "False", "False", "False", "", "", ""]
        ],
        _ => Enumerable.Range(1, 3).Select(row => list.Columns.Select(c => c.Number ? (row * 7).ToString() : c.Key + " " + row).ToArray()).ToArray()
    };

    /// <summary>The entries that a filter for errors, for everything or for refused sign-ins finds.</summary>
    internal static string Events(string body)
    {
        var log = body.Split("LogName = '")[1].Split('\'')[0];
        string[][] rows = body.Contains("Keywords = 4503") ? [["2026-12-28 08:35", "Audit failure", "4625", "Microsoft-Windows-Security-Auditing", "An account failed to log on. Account Name: kiosk", "An account failed to log on.\r\n\r\nAccount Name: kiosk\r\nFailure Reason: Unknown user name or bad password.", "Logon", "", "31011", "868", log]]
            : log == "System" ?
            [
                ["2026-12-28 14:02", "Error", "7031", "Service Control Manager", "The Print Spooler service terminated unexpectedly. It has done this 1 time(s).", "The Print Spooler service terminated unexpectedly.  It has done this 1 time(s).\r\nThe following corrective action will be taken in 5000 milliseconds: Restart the service.", "", "", "24011", "844", log],
                ["2026-12-28 08:36", "Warning", "1014", "Microsoft-Windows-DNS-Client", "Name resolution for the name wpad.atolye.example timed out after none of the configured DNS servers responded.", "Name resolution for the name wpad.atolye.example timed out after none of the configured DNS servers responded. Client PID 1588.", "", @"NT AUTHORITY\NETWORK SERVICE", "23980", "1588", log],
                ["2026-12-27 17:50", "Error", "10016", "Microsoft-Windows-DistributedCOM", "The application-specific permission settings do not grant Local Activation permission for the COM Server application.", "The application-specific permission settings do not grant Local Activation permission for the COM Server application.", "", @"NT AUTHORITY\LOCAL SERVICE", "23902", "1100", log],
                ["2026-12-26 09:14", "Critical", "41", "Microsoft-Windows-Kernel-Power", "The system has rebooted without cleanly shutting down first.", "The system has rebooted without cleanly shutting down first. This error could be caused if the system stopped responding, crashed, or lost power unexpectedly.", "(63)", @"NT AUTHORITY\SYSTEM", "23611", "4", log]
            ]
            : [["2026-12-28 10:21", "Error", "1000", "Application Error", "Faulting application name: OUTLOOK.EXE", "Faulting application name: OUTLOOK.EXE, version: 16.0.19426.20170", "Application Crashing Events", "", "18390", "7044", log]];
        return JsonSerializer.Serialize(new { Machine = Name, Rows = rows });
    }

    private static string Applications()
    {
        static object App(string name, string version, string publisher, string installed, int size, string scope, string uninstall, string key, string folder = "", string link = "", string quiet = "", bool hidden = false) =>
            new { Name = name, Version = version, Publisher = publisher, Installed = installed, Size = size.ToString(), Scope = scope, Uninstall = uninstall, Hidden = hidden,
                More = new[] { quiet, "", folder, "", link, "", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + key } };
        return JsonSerializer.Serialize(new { Machine = Name, Apps = new[]
        {
            App("Google Chrome", "143.0.7499.110", "Google LLC", "20261218", 0, "64 bit", "MsiExec.exe /X{2D0C6C1F-0B6B-3E0B-9E1D-8A5B1C2D3E4F}", "{2D0C6C1F-0B6B-3E0B-9E1D-8A5B1C2D3E4F}"),
            App("7-Zip 26.01 (x64)", "26.01", "Igor Pavlov", "20261103", 5938, "64 bit", "\"C:\\Program Files\\7-Zip\\Uninstall.exe\"", "7-Zip", @"C:\Program Files\7-Zip\", "https://www.7-zip.org/support.html", "\"C:\\Program Files\\7-Zip\\Uninstall.exe\" /S"),
            App("Adobe Acrobat (64-bit)", "25.001.20997", "Adobe", "20261209", 1289216, "64 bit", "MsiExec.exe /I{AC76BA86-1033-FF00-7760-BC15014EA700}", "{AC76BA86-1033-FF00-7760-BC15014EA700}"),
            App("Microsoft Edge", "143.0.3650.96", "Microsoft Corporation", "20261220", 0, "32 bit", "\"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\143.0.3650.96\\Installer\\setup.exe\" --uninstall --system-level", "Microsoft Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application"),
            App("Microsoft Visual C++ 2015-2022 Redistributable (x64)", "14.44.35211", "Microsoft Corporation", "20260914", 21094, "32 bit", "\"C:\\ProgramData\\Package Cache\\{d8bbe9f9}\\VC_redist.x64.exe\" /uninstall", "{d8bbe9f9}"),
            App("Notepad++ (64-bit x64)", "8.9.1", "Notepad++ Team", "20261027", 16384, "64 bit", "\"C:\\Program Files\\Notepad++\\uninstall.exe\"", "Notepad++"),
            App("Visual Studio Code (User)", "1.107.1", "Microsoft Corporation", "20261215", 430080, "ATOLYE\\ayse.yilmaz", "\"C:\\Users\\ayse.yilmaz\\AppData\\Local\\Programs\\Microsoft VS Code\\unins000.exe\"", "{771FD6B0-FA20-440A-A002-3B3BAC16DC50}_is1"),
            App("Microsoft Visual C++ 2022 X64 Minimum Runtime", "14.44.35211", "Microsoft Corporation", "20260914", 2048, "64 bit", "MsiExec.exe /I{86AB2CC9}", "{86AB2CC9}", hidden: true)
        } });
    }

    // ---- Group Policy, as gpresult writes it ----

    private const string Types = "xmlns=\"http://www.microsoft.com/GroupPolicy/Types\"", Domain = "{31B2F340-016D-11D2-945F-00C04FB984F9}", Desk = "{6AC1786C-016F-11D2-945F-00C04FB984F9}", Office = "{B1D4C2A7-5E60-4F0B-8B1E-2C9A7D3E6F55}";

    private static string Gpo(string id, string name, string place, int applied, int order, string areas, bool enforced = false, string filter = "", bool allowed = true) =>
        $"""<GPO><Name>{name}</Name><Path><Identifier {Types}>{id}</Identifier><Domain {Types}>atolye.example</Domain></Path><VersionDirectory>14</VersionDirectory><VersionSysvol>14</VersionSysvol><Enabled>true</Enabled><IsValid>true</IsValid><FilterAllowed>{(allowed ? "true" : "false")}</FilterAllowed><AccessDenied>false</AccessDenied><Link><SOMPath>{place}</SOMPath><SOMOrder>1</SOMOrder><AppliedOrder>{applied}</AppliedOrder><LinkOrder>{order}</LinkOrder><Enabled>true</Enabled><NoOverride>{(enforced ? "true" : "false")}</NoOverride></Link><SecurityFilter>NT AUTHORITY\Authenticated Users</SecurityFilter>{(filter.Length > 0 ? $"<FilterID>{Office}</FilterID><FilterName>{filter}</FilterName>" : "")}{string.Concat(areas.Split(',').Select(a => $"<ExtensionName>{a}</ExtensionName>"))}</GPO>""";

    private static string Policy(string gpo, string name, string state, string category, string explain, string fields = "", int precedence = 1) => Set("Policy", gpo, precedence,
        $"<q1:Name>{name}</q1:Name><q1:State>{state}</q1:State><q1:Explain>{explain}</q1:Explain><q1:Supported>En az Windows 10</q1:Supported><q1:Category>{category}</q1:Category>{fields}");

    private static string Set(string kind, string gpo, int precedence, string content) =>
        $"""<q1:{kind}><GPO xmlns="http://www.microsoft.com/GroupPolicy/Settings/Base"><Identifier {Types}>{gpo}</Identifier><Domain {Types}>atolye.example</Domain></GPO><Precedence xmlns="http://www.microsoft.com/GroupPolicy/Settings/Base">{precedence}</Precedence>{content}</q1:{kind}>""";

    private static string Area(string name, params string[] settings) =>
        $"""<ExtensionData><Extension xmlns:q1="http://www.microsoft.com/GroupPolicy/Settings/X" xmlns="http://www.microsoft.com/GroupPolicy/Settings">{string.Concat(settings)}</Extension><Name xmlns="http://www.microsoft.com/GroupPolicy/Settings">{name}</Name></ExtensionData>""";

    private static object Report(string account, string content)
    {
        var part = account.Length == 0 ? "ComputerResults" : "UserResults";
        var memory = new MemoryStream();
        using (var zip = new GZipStream(memory, CompressionMode.Compress))
            zip.Write([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes($"""<?xml version="1.0" encoding="utf-16"?><Rsop xmlns="http://www.microsoft.com/GroupPolicy/Rsop"><DataType>LoggedData</DataType><{part}><Name>{Name}</Name>{content}</{part}></Rsop>""")]);
        return new { Account = account, Xml = Convert.ToBase64String(memory.ToArray()), Said = "", Found = Array.Empty<string[]>() };
    }

    private static string Policies(bool computer, bool users)
    {
        const string update = "Windows Bileşenleri/Windows Update/Son kullanıcı deneyimini yönetme", defender = "Windows Bileşenleri/Microsoft Defender Virüsten Koruma";
        var machine = Report("",
            Gpo(Desk, "İstemci güvenliği", "atolye.example/Bilgisayarlar/Atölye", 1, 1, "Registry,Security,{35378EAC-683F-11D2-A89A-00C04FBBCFA2}", enforced: true) +
            Gpo(Domain, "Default Domain Policy", "atolye.example", 2, 1, "Registry,Security") + Gpo(Office, "Yalnız sunucular", "atolye.example", 0, 2, "Registry", filter: "Sunucu mu", allowed: false) +
            Area("Registry",
                Policy(Desk, "Otomatik Güncelleştirmeleri Yapılandır", "Enabled", update, "Bu ilke ayarı, bu bilgisayarın güvenlik güncelleştirmelerini ve diğer önemli yüklemeleri Windows'un otomatik güncelleştirme hizmetiyle alıp almayacağını belirtir.",
                    "<q1:DropDownList><q1:Name>Otomatik güncelleştirmeyi yapılandır:</q1:Name><q1:State>Enabled</q1:State><q1:Value><q1:Name>4 - Otomatik karşıdan yükle ve yüklemeyi zamanla</q1:Name></q1:Value></q1:DropDownList><q1:Numeric><q1:Name>Yükleme saati</q1:Name><q1:State>Enabled</q1:State><q1:Value>3</q1:Value></q1:Numeric>"),
                Policy(Domain, "Otomatik Güncelleştirmeleri Yapılandır", "Disabled", update, "", precedence: 2),
                Policy(Desk, "Çıkarılabilir sürücüleri tara", "Enabled", defender + "/Tarama", "Tam tarama sırasında USB bellek gibi çıkarılabilir sürücülerin de taranmasını sağlar."),
                Policy(Desk, "Uzak Masaüstü Hizmetleri'ni kullanarak kullanıcıların uzaktan bağlanmasına izin ver", "Enabled", "Windows Bileşenleri/Uzak Masaüstü Hizmetleri/Uzak Masaüstü Oturumu Ana Bilgisayarı/Bağlantılar", "Kullanıcıların bu bilgisayara uzaktan bağlanıp bağlanamayacağını belirler."),
                Policy(Domain, "Tüm Çıkarılabilir Depolama sınıfları: Tüm erişimi engelle", "Disabled", "Sistem/Çıkarılabilir Depolama Erişimi", "Tüm çıkarılabilir depolama sınıflarına erişimi yapılandırır.")) +
            Area("Security",
                Set("Account", Domain, 1, "<q1:Name>MinimumPasswordLength</q1:Name><q1:SettingNumber>12</q1:SettingNumber><q1:Type>Password</q1:Type>"),
                Set("Account", Domain, 1, "<q1:Name>LockoutBadCount</q1:Name><q1:SettingNumber>10</q1:SettingNumber><q1:Type>Account Lockout</q1:Type>"),
                Set("UserRightsAssignment", Desk, 1, $"<q1:Name>SeRemoteInteractiveLogonRight</q1:Name><q1:Member><Name {Types}>BUILTIN\\Administrators</Name></q1:Member><q1:Member><Name {Types}>ATOLYE\\Destek</Name></q1:Member>")));
        var person = Report(@"ATOLYE\ayse.yilmaz",
            Gpo(Office, "Ofis kullanıcıları", "atolye.example/Kullanıcılar/Atölye", 1, 1, "Registry,Drive Maps") + Gpo(Domain, "Default Domain Policy", "atolye.example", 2, 1, "Registry") +
            Area("Registry",
                Policy(Office, "Ekran koruyucuyu parola korumalı yap", "Enabled", "Denetim Masası/Kişiselleştirme", "Bilgisayarda kullanılan ekran koruyucuların parola korumalı olup olmayacağını belirler."),
                Policy(Office, "Ekran koruyucu zaman aşımı", "Enabled", "Denetim Masası/Kişiselleştirme", "Ekran koruyucunun başlaması için kullanıcının ne kadar süre işlem yapmaması gerektiğini belirtir.", "<q1:Numeric><q1:Name>Saniye:</q1:Name><q1:State>Enabled</q1:State><q1:Value>600</q1:Value></q1:Numeric>"),
                Policy(Domain, "Kayıt defteri düzenleme araçlarına erişimi engelle", "Enabled", "Sistem", "Windows kayıt defteri düzenleyicisi Regedit.exe'yi devre dışı bırakır.")) +
            Area("Drive Maps", Set("Drive", Office, 1, "<q1:Properties action=\"U\" path=\"\\\\srv-dosya\\ortak\" letter=\"S\" />").Replace("<q1:Drive>", "<q1:Drive name=\"S:\">")));
        return JsonSerializer.Serialize(new { Machine = Name, Reports = new[] { computer ? machine : null, users ? person : null }.OfType<object>() });
    }

    // ---- Counters ----

    private const long Memory = 17_179_869_184;
    private const int Processors = 14;

    private static double Use(int at) => Math.Clamp(21 + 9 * Math.Sin(at / 9d) + 6 * Math.Sin(at / 3.7) + (at % 53 < 7 ? 38 - 4 * Math.Abs(at % 53 - 3) : 0), 2, 97);
    private static double Core(int core, int at) => Math.Clamp(Use(at) * (0.55 + 0.07 * core) + 9 * Math.Sin(at / 4d + core), 1, 100);

    /// <summary>The counters grow from look to look, two seconds apart.</summary>
    internal static string Counters(int look)
    {
        const long second = 10_000_000;
        var time = (1000 + 2L * look) * second;
        long Sum(Func<int, double> perSecond) => (long)Enumerable.Range(0, look + 1).Sum(at => 2 * perSecond(at));
        string[] Processor(string name, Func<int, double> use) => [name, $"{Sum(at => (100 - use(at)) * 1e5)}", $"{time}", "2700"];
        double Busy(int at) => Math.Clamp(9 + 7 * Math.Sin(at / 6d) + (at % 41 < 5 ? 55 : 0), 0, 100);
        double In(int at) => 1e5 * (9 + 7 * Math.Sin(at / 8d) + (at % 37 < 9 ? 34 : 0));
        double Out(int at) => 1e5 * (3 + 2 * Math.Sin(at / 5d) + (at % 61 < 6 ? 12 : 0));
        string[] Process(string name, int id, double share, double megabytes, double transfer) =>
            [name, $"{id}", $"{Sum(at => share * Use(at) * Processors * 1e5)}", $"{(long)(megabytes * (1 << 20))}", $"{Sum(_ => transfer)}", "0", $"{time}"];
        return JsonSerializer.Serialize(new
        {
            Machine = Name, Total = $"{Memory}",
            Cpu = Enumerable.Range(0, Processors).Select(core => Processor("0," + core, at => Core(core, at))).Append(Processor("_Total", Use)).ToArray(),
            Memory = new[] { new[] { $"{(long)(Memory * (0.36 - 0.03 * Math.Sin(look / 20d) - 0.0002 * look))}", "14495514624", "22548578304", "2147483648" } },
            System = new[] { new[] { "286", "4127", "0", $"{(2_001_600L + 2 * look) * 1000}", "1000" } },
            Disk = new[] { new[] { "0 C:", $"{Sum(at => (100 - Busy(at)) * 1e5)}", $"{Sum(at => Busy(at) * 4e5)}", $"{Sum(at => Busy(at) * 1.5e5)}", "1", $"{time}" }, ["1 D:", $"{Sum(_ => 98.6 * 1e5)}", "0", $"{Sum(_ => 2.1e5)}", "0", $"{time}"] },
            Network = new[] { new[] { "Intel[R] Ethernet Connection [18] I219-LM", $"{Sum(In)}", $"{Sum(Out)}", "1000000000", $"{time}" } },
            Process = new[]
            {
                Process("Idle", 0, 3, 0, 0), Process("chrome", 9120, 0.31, 812, 2.4e6), Process("OUTLOOK", 7044, 0.12, 403, 3.1e5), Process("MsMpEng", 3312, 0.17, 268, 6.2e6), Process("Teams", 8216, 0.09, 611, 4.4e5),
                Process("explorer", 5880, 0.04, 141, 2e4), Process("svchost", 1460, 0.03, 96, 9e4), Process("dwm", 1284, 0.06, 118, 0), Process("SearchIndexer", 6120, 0.05, 74, 1.1e6), Process("WmiPrvSE", 4988, 0.03, 38, 1e4), Process("lsass", 868, 0.01, 27, 5e3)
            }
        });
    }

    // ---- Files ----

    /// <summary>Two drives as they look on an office computer, in a folder of their own.</summary>
    internal static string Drives()
    {
        var root = Directory.CreateTempSubdirectory("beradmin-drives").FullName;
        var made = new List<(string Path, DateTime Changed)>();
        void Folder(string path, string changed) => made.Add((Directory.CreateDirectory(Path.Combine(root, path)).FullName, DateTime.Parse(changed, System.Globalization.CultureInfo.InvariantCulture)));
        void Document(string path, int size, string changed, FileAttributes attributes = 0)
        {
            var file = Path.Combine(root, path);
            using (var stream = File.Create(file)) stream.SetLength(size);
            made.Add((file, DateTime.Parse(changed, System.Globalization.CultureInfo.InvariantCulture)));
            if (attributes != 0) File.SetAttributes(file, attributes);
        }
        foreach (var (path, changed) in new[] { ("C/Kurulum", "2026-12-22 14:05"), ("C/PerfLogs", "2026-04-01 10:26"), ("C/Program Files", "2026-12-18 09:12"), ("C/Program Files (x86)", "2026-12-20 11:40"), ("C/ProgramData", "2026-12-27 16:33"),
            ("C/Users", "2026-11-03 08:20"), ("C/Users/ayse.yilmaz", "2026-12-28 08:36"), ("C/Users/ayse.yilmaz/Desktop", "2026-12-28 15:10"), ("C/Users/Public", "2026-04-01 10:26"), ("C/Windows", "2026-12-28 03:14"), ("C/Windows/System32", "2026-12-28 03:14"), ("D/Yedek", "2026-12-24 18:00") }) Folder(path, changed);
        Document("C/pagefile.sys", 4096, "2026-12-28 08:35", FileAttributes.Hidden | FileAttributes.System);
        Document("C/kurulum-günlüğü.txt", 48_213, "2026-12-22 14:09");
        Document("C/envanter.xlsx", 1_318_912, "2026-12-26 17:42");
        Document("C/Kurulum/sürücü.zip", 5_242_880, "2026-12-22 13:58");
        Document("C/Kurulum/oku.txt", 0, "2026-12-22 13:59");
        Document("C/Kurulum/kur.exe", 300_000, "2026-12-22 14:00");
        Document("C/Users/ayse.yilmaz/Desktop/rapor.docx", 88_064, "2026-12-28 15:10");
        // Making something in a folder gives the folder a new date.
        foreach (var (path, changed) in made.AsEnumerable().Reverse())
            if (Directory.Exists(path)) Directory.SetLastWriteTime(path, changed);
            else if ((File.GetAttributes(path) & FileAttributes.System) == 0) File.SetLastWriteTime(path, changed);
        return root;
    }

    internal const string Network = """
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
