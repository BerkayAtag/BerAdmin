using BerAdmin.Core;
var passed=0;
void Check(string name,bool ok){if(!ok)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);passed++;}
Check("FQDN clean",Target.Parse(" Work-01.lab.example. ") is {Host:"work-01.lab.example",IsIp:false});
Check("valid IPv4",Target.Parse("192.0.2.10") is {IsIp:true});
Check("valid IPv6",Target.Parse("[2001:db8::1]")is{Host:"2001:db8::1",IsIp:true});
foreach(var x in new[]{"","-evil", "foo;Write-Host", "host&cmd","https://example.com","192.0.2.999","127.1","0x7f.0.0.1","10.2.3.04","host:5985","user@host","host\\C$","host name","localhost","::1","127.0.0.1","0.0.0.0","224.0.0.1","fe80::1%12"})
    Check("reject "+x,Target.Parse(x)==null);
Check("valid NetBIOS",Target.Parse("LAB-PC01")is{Host:"lab-pc01",Kind:TargetKind.Hostname});
await LabAccessChecks.RunAsync(Check);
await ResolverChecks.RunAsync(Check);
RemoteChecks.Run(Check);
AccountChecks.Run(Check);
await HandoffChecks.RunAsync(Check);
ApplicationChecks.Run(Check);
FileChecks.Run(Check);
WireChecks.Run(Check);
PolicyChecks.Run(Check);
ResourceChecks.Run(Check);
ActionChecks.Run(Check);
RegistryChecks.Run(Check);
TerminalChecks.Run(Check);
ScriptChecks.Run(Check);
SuppliedToolChecks.Run(Check);
await ToolboxChecks.RunAsync(Check);
Console.WriteLine($"{passed} checks passed.");
