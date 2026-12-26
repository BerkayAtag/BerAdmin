using BerAdmin.Core;
using System.Net;
var passed=0;
void Check(string name,bool ok){if(!ok)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);passed++;}
Check("FQDN clean",Target.Parse(" Work-01.lab.example. ") is {Host:"work-01.lab.example",IsIp:false});
Check("valid IPv4",Target.Parse("192.0.2.10") is {IsIp:true});
Check("valid IPv6 UNC",Target.Parse("[2001:db8::1]")?.SharePath==@"\\2001-db8--1.ipv6-literal.net\C$");
foreach(var x in new[]{"","-evil", "foo;Write-Host", "host&cmd","https://example.com","192.0.2.999","127.1","0x7f.0.0.1","10.2.3.04","host:5985","user@host","host\\C$","host name","localhost","::1","127.0.0.1","0.0.0.0","224.0.0.1","fe80::1%12"})
    Check("reject "+x,Target.Parse(x)==null);
Check("valid NetBIOS",Target.Parse("LAB-PC01")?.SharePath==@"\\lab-pc01\C$");
var ip=Target.Parse("192.0.2.10")!;
Check("unverified PTR unavailable",ip.WinRmHost(null,new[]{IPAddress.Parse("192.0.2.10")})==null);
Check("mismatched PTR unavailable",ip.WinRmHost("labpc.example.test",new[]{IPAddress.Parse("192.0.2.11")})==null);
Check("verified PTR available",ip.WinRmHost("labpc.example.test",new[]{IPAddress.Parse("192.0.2.10")})=="labpc.example.test");
Check("ambiguous PTR unavailable",ip.WinRmHost("labpc.example.test",new[]{IPAddress.Parse("192.0.2.10"),IPAddress.Parse("192.0.2.11")})==null);
Check("IP as PTR rejected",ip.WinRmHost("192.0.2.10",new[]{IPAddress.Parse("192.0.2.10")})==null);
Check("WinRM auth error",InventoryResult.Parse("""{"ok":false,"code":"access","message":"denied"}""").Code=="access");
Check("invalid JSON isolated",InventoryResult.Parse("not json").Code=="invalid");
Check("structured empty tab",InventoryResult.Parse("""{"ok":true,"rows":[]}""") is {Ok:true,Rows.Count:0});
Check("structured item",InventoryResult.Parse("""{"ok":true,"rows":[{"Ad":"Spooler","Durum":"Running"}]}""").Rows[0]["Ad"]=="Spooler");
await LabAccessChecks.RunAsync(Check);
await InventoryChecks.RunAsync(Check);
await ListChecks.RunAsync(Check);
await HandoffChecks.RunAsync(Check);
await ApplicationChecks.RunAsync(Check);
await ToolboxChecks.RunAsync(Check);
Console.WriteLine($"{passed} checks passed.");
