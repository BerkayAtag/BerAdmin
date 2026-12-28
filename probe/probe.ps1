param([string]$Part)
$ErrorActionPreference='Continue'
$env:PSModulePath=$null
New-Item -ItemType Directory shots -Force | Out-Null
$wpf = Split-Path (Get-ChildItem "$PSHOME/UIAutomationClient.dll").FullName
Add-Type -Path "$PSScriptRoot/Probe.cs" -ReferencedAssemblies 'System.Collections','System.Linq','System.ComponentModel.Primitives','System.Diagnostics.Process','System.Runtime.InteropServices','System.Threading','System.Runtime',"$PSHOME/UIAutomationClient.dll","$PSHOME/UIAutomationTypes.dll",'WindowsBase','System.Collections.Specialized','System.Console'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
function Shot($name){ $b=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $i=[Drawing.Bitmap]::new($b.Width,$b.Height); $g=[Drawing.Graphics]::FromImage($i); try{$g.CopyFromScreen(0,0,0,0,$i.Size); $i.Save("$PWD/shots/$name.png")}catch{} }
$t='beradmin-target.lab.test'; $short='beradmin-target'; $pw='Pr0be!'+[guid]::NewGuid().ToString('N').Substring(0,12)
net user remoteadmin $pw /add /y | Out-Null; net localgroup Administrators remoteadmin /add | Out-Null
$machine=$env:COMPUTERNAME
function Look($label,$file,[string[]]$arguments,$account,$wait=14){
  $before=[P]::Windows(); $clock=[Diagnostics.Stopwatch]::StartNew()
  $envs=[Collections.Generic.Dictionary[string,string]]::new(); $envs['__COMPAT_LAYER']='RunAsInvoker'
  try { $p = if($account){[P]::Start('remoteadmin',$machine,$pw,$file,$arguments,$envs,$false,$false)}else{[P]::Start([NullString]::Value,[NullString]::Value,[NullString]::Value,$file,$arguments,$envs,$false,$false)} } catch { "== $label FAILED $($_.Exception.InnerException.Message)"; return }
  Start-Sleep $wait
  "== $label  [$([IO.Path]::GetFileName($file)) $($arguments -join ' ')]"
  foreach($w in [P]::Windows()){ if(!$before.Contains($w)){ "   window '$([P]::Title($w))'"; "     labels: "+(([P]::Labels($w)|Select-Object -First 25) -join ' / '); "     tree: "+([P]::Tree($w) -join ' / ') } }
  Shot ($label -replace '[^\w-]','_')
  foreach($w in [P]::Windows()){ if(!$before.Contains($w)){ [P]::Close($w) } }
  Start-Sleep 1
  Get-Process mmc,msinfo32,perfmon,mstsc,msra,explorer -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -ne 'explorer' } | Stop-Process -Force -ErrorAction SilentlyContinue
}
$s="$env:SystemRoot\System32"; $mmc="$s\mmc.exe"; $no='no-such-machine.lab.test'
if($Part -eq 'consoles'){
  foreach($c in @(
    @('taskschd=',"$s\taskschd.msc","/computer=$no"), @('taskschd-colon',"$s\taskschd.msc","/computer:$no"),
    @('diskmgmt',"$s\diskmgmt.msc","/computer=$no"), @('lusrmgr',"$s\lusrmgr.msc","/computer=$no"), @('certlm',"$s\certlm.msc","/computer=$no"),
    @('gpedit',"$s\gpedit.msc",'/gpcomputer:',$no), @('gpedit-joined',"$s\gpedit.msc","/gpcomputer:$no"), @('wf',"$s\wf.msc","/computer=$no"), @('devmgmt',"$s\devmgmt.msc","/computer=$no"),
    @('fsmgmt',"$s\fsmgmt.msc","/computer=$no"), @('perfmon',"$s\perfmon.msc","/computer=$no"))){
    Look "missing-$($c[0])" $mmc $c[1..9] $false }
  Look 'missing-msinfo32' "$s\msinfo32.exe" @('/computer',$no) $false 25
  exit 0
}
# ---- account ----
$folder=New-Item -ItemType Directory "$env:RUNNER_TEMP\ps" -Force
Invoke-WebRequest https://download.sysinternals.com/files/PSTools.zip -OutFile "$folder\p.zip"; Expand-Archive "$folder\p.zip" $folder -Force
$ps="$folder\PsExec64.exe"
function Net($run,$tag){ $envs=[Collections.Generic.Dictionary[string,string]]::new(); $envs['BERADMIN_RUN']=$run
  $clock=[Diagnostics.Stopwatch]::StartNew()
  try{ $p=[P]::Start('remoteadmin',$machine,$pw,"$s\cmd.exe",[string[]]@('/d','/s','/c','"%BERADMIN_RUN%"'),$envs,$true,$true) }catch{ "== $tag FAILED $($_.Exception.InnerException.Message)"; return }
  $p.StandardInput.Close(); $o=$p.StandardOutput.ReadToEndAsync(); $e=$p.StandardError.ReadToEndAsync(); if(!$p.WaitForExit(90000)){"timeout"; $p.Kill($true)}
  "== $tag exit $($p.ExitCode) in $($clock.Elapsed.TotalSeconds) s; out: $($o.Result.Trim()); err: $(($e.Result -split "`r|`n" | Where-Object {$_.Trim()}) -join ' | ')" }
# cmd quoting variants
$pad = 'x' * 2500
$inner = "`$f = `$env:SystemRoot + '\Temp\probe1.txt'; `$x = '$pad'; [IO.File]::WriteAllText(`$f, [Security.Principal.WindowsIdentity]::GetCurrent().Name + ' ' + `$env:COMPUTERNAME + ' %COMPUTERNAME% & | > < ^ ' + `$x.Length)"
Net "`"$ps`" -accepteula -nobanner \\$t powershell.exe -NoLogo -NoProfile -NonInteractive -InputFormat None -Command `"$inner`"" 'psexec long command as remoteadmin'
Get-Content "$env:SystemRoot\Temp\probe1.txt" -ErrorAction Continue
Net "`"$ps`" -accepteula -nobanner \\$t cmd /c whoami" 'whoami direct'
# wrong password
$good=$pw; $script:pw='wrong'; Net "`"$ps`" -accepteula -nobanner \\$t cmd /c whoami" 'wrong password'; $script:pw=$good
# direct long command line without the middleman
try{ $p=[P]::Start('remoteadmin',$machine,$pw,"$s\cmd.exe",[string[]]@('/c','rem',$pad),$null,$true,$false); $p.WaitForExit(); "== long command line ok exit $($p.ExitCode)" }catch{ "== long command line: $($_.Exception.InnerException.Message)" }
# what happens on the target when the local PsExec is killed
$q=[P]::Start('remoteadmin',$machine,$pw,$ps,[string[]]@('-accepteula','-nobanner',"\\$t",'ping.exe','-n','60','127.0.0.1'),$null,$true,$false)
Start-Sleep 8; "== ping on target before kill: $(@(Get-Process ping -ErrorAction SilentlyContinue).Count)"; $q.Kill($true); Start-Sleep 5
"   after kill: ping $(@(Get-Process ping -ErrorAction SilentlyContinue).Count) service $(@(Get-Process PSEXESVC -ErrorAction SilentlyContinue).Count)"; Get-Process ping -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep 12
# concurrency
$q=[P]::Start('remoteadmin',$machine,$pw,$ps,[string[]]@('-accepteula','-nobanner',"\\$t",'ping.exe','-n','40','127.0.0.1'),$null,$true,$false)
Start-Sleep 8
Net "`"$ps`" -accepteula -nobanner \\$t cmd /c echo second" 'second at the same time'
"   first still running: $(!$q.HasExited), ping $(@(Get-Process ping -ErrorAction SilentlyContinue).Count)"
Net "`"$ps`" -accepteula -nobanner \\$t cmd /c echo third" 'third at the same time'
"   first still running: $(!$q.HasExited)"; $q.WaitForExit(60000)|Out-Null; "   first exit $($q.ExitCode)"
Start-Sleep 12
# long tools through PsExec
foreach($c in 'sfc.exe /verifyonly','dism.exe /Online /Cleanup-Image /CheckHealth','klist.exe -li 0x3e7','gpresult.exe /r /scope computer','quser.exe','dsregcmd.exe /status','gpupdate.exe /target:computer /force'){
  $exe,$rest=$c -split ' ',2
  if($exe -eq 'sfc.exe'){continue}
  $sc="`$o = & ([Environment]::SystemDirectory + '\$exe') $rest 2>&1 | Out-String -Width 160; [IO.File]::WriteAllText(`$env:SystemRoot + '\Temp\probe2.txt', `$o); exit `$LASTEXITCODE"
  Remove-Item "$env:SystemRoot\Temp\probe2.txt" -ErrorAction SilentlyContinue
  Net "`"$ps`" -accepteula -nobanner \\$t powershell.exe -NoLogo -NoProfile -NonInteractive -InputFormat None -Command `"$sc`"" "tool $c"
  (Get-Content "$env:SystemRoot\Temp\probe2.txt" -ErrorAction SilentlyContinue | Where-Object {$_.Trim()} | Select-Object -First 6 | ForEach-Object {'     '+$_})
}
# share
"== share: connect $([P]::Connect("\\$t\C$","$machine\remoteadmin",$pw)); again by short name $([P]::Connect("\\$short\C$","$machine\remoteadmin",$pw)); conflicting $([P]::Connect("\\$t\ADMIN$",'nobody','x')); list $((Get-ChildItem "\\$t\C$" -ErrorAction Continue).Count)"
net use
"== disconnect $([P]::Disconnect("\\$t\C$"))"
# consoles as the other account
$cases=@(@('compmgmt',$mmc,"$s\compmgmt.msc","/computer=$t"),@('services',$mmc,"$s\services.msc","/computer=$t"),@('eventvwr',$mmc,"$s\eventvwr.msc","/computer:$t"),
 @('lusrmgr',$mmc,"$s\lusrmgr.msc","/computer=$t"),@('taskschd',$mmc,"$s\taskschd.msc","/computer=$t"),@('diskmgmt',$mmc,"$s\diskmgmt.msc","/computer=$t"),@('gpedit',$mmc,"$s\gpedit.msc",'/gpcomputer:',$t),@('certlm',$mmc,"$s\certlm.msc","/computer=$t"),
 @('msinfo32',"$s\msinfo32.exe",'/computer',$t),@('msra',"$s\msra.exe",'/offerra',$t))
foreach($c in $cases){ Look "account-$($c[0])" $c[1] $c[2..9] $true 12 }
exit 0
