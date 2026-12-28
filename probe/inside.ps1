param($machine,$ips)
$ErrorActionPreference='Continue'
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Text; using System.Security.Principal; using System.IO;
public static class N {
  [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct SI{ public int cb; public string r,d,t; public int x,y,xs,ys,xc,yc,f,fl; public short sw,cb2; public IntPtr r2,i,o,e; }
  [StructLayout(LayoutKind.Sequential)] struct PI{ public IntPtr p,t; public int pid,tid; }
  [DllImport("advapi32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool CreateProcessWithLogonW(string u,string d,string p,int f,string a,StringBuilder c,int cf,[MarshalAs(UnmanagedType.LPWStr)] string env,string dir,ref SI s,out PI pi);
  [DllImport("advapi32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool LogonUserW(string u,string d,string p,int t,int pr,out IntPtr h);
  [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint ms);
  [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h,out int c);
  static string Env(){ var b=new StringBuilder(); foreach(System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables()) b.Append(e.Key).Append((char)61).Append(e.Value).Append((char)0); return b.Append((char)0).ToString(); }
  public static string Run(string u,string d,string p,string cmd){ var s=new SI(); s.cb=Marshal.SizeOf(typeof(SI)); PI pi; if(!CreateProcessWithLogonW(u,d,p,2,null,new StringBuilder(cmd),0x08000400,Env(),"c:\\windows\\system32",ref s,out pi)) return "start failed "+Marshal.GetLastWin32Error(); WaitForSingleObject(pi.p,120000); int c; GetExitCodeProcess(pi.p,out c); return "exit "+c; }
  public static string List(string u,string d,string p,string path){ IntPtr h; if(!LogonUserW(u,d,p,9,3,out h)) return "logon failed "+Marshal.GetLastWin32Error(); using(WindowsIdentity.Impersonate(h)){ try{ return "files "+Directory.GetFileSystemEntries(path).Length; }catch(Exception e){ return e.GetType().Name+" 0x"+e.HResult.ToString("X8")+" "+e.Message; } } }
}
'@
"inside $env:COMPUTERNAME as $(whoami); seclogon $((Get-Service seclogon).Status) $((Get-Service seclogon).StartType)"
$pw=[IO.File]::ReadAllText('c:\w\pw.txt'); $t='target.lab.test'; $o="$env:TEMP\out.txt"
foreach($ip in $ips -split ','){ foreach($port in 445,135,5985){ $c=New-Object Net.Sockets.TcpClient; "  $ip $port "+$(try{ $c.ConnectAsync($ip,$port).Wait(4000) }catch{ $_.Exception.InnerException.InnerException.Message }) }
 "  list $ip : "+[N]::List('remoteadmin',$machine,$pw,"\\$ip\ADMIN$\Temp") }
"list good: "+[N]::List('remoteadmin',$machine,$pw,"\\$t\ADMIN$\Temp")
"list wrong: "+[N]::List('remoteadmin',$machine,'wrong',"\\$t\ADMIN$\Temp")
"list unknown: "+[N]::List('nobody',$machine,$pw,"\\$t\ADMIN$\Temp")
"list no domain: "+[N]::List('remoteadmin','.',$pw,"\\$t\ADMIN$\Temp")
try{ "list as me: "+[IO.Directory]::GetFileSystemEntries("\\$t\ADMIN$\Temp").Length }catch{ "list as me: "+$_.Exception.InnerException.Message }
"plain cmd: "+[N]::Run('remoteadmin',$machine,$pw,"c:\windows\system32\cmd.exe /c echo hi> `"$o`""); if(Test-Path $o){Get-Content $o}
foreach($secret in $pw,'wrong'){ Remove-Item $o -ErrorAction SilentlyContinue
 $env:BERADMIN_RUN="`"c:\w\PsExec64.exe`" -accepteula -nobanner \\$t cmd /c whoami ^& hostname"
 "psexec: "+[N]::Run('remoteadmin',$machine,$secret,"c:\windows\system32\cmd.exe /d /s /c `"%BERADMIN_RUN% > `"$o`" 2>&1`""); if(Test-Path $o){Get-Content $o | Where-Object {$_.Trim()}} }
"net use:"; net use
