# Builds what a release contains: BerAdmin-Setup.exe, BerAdmin-portable-x64.zip and SHA256SUMS.txt.
# Needs the .NET 10 SDK and Inno Setup 6 on Windows. Nothing is signed or published here.
param([string]$Output = (Join-Path $PSScriptRoot '../out'))
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$project = Join-Path $root 'src/BerAdmin.Desktop/BerAdmin.Desktop.csproj'
$version = ([xml](Get-Content $project -Raw)).SelectSingleNode('//Version').InnerText
$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (!$iscc) { throw 'Inno Setup 6 was not found: https://jrsoftware.org/isdl.php' }

$app = Join-Path $Output 'BerAdmin'
$release = Join-Path $Output 'release'
foreach ($folder in $app, $release) { if (Test-Path $folder) { Remove-Item $folder -Recurse -Force } }
New-Item -ItemType Directory $release -Force | Out-Null
dotnet publish $project -c Release -r win-x64 --self-contained true -p:DebugType=none -o $app
if ($LASTEXITCODE) { throw 'Publish failed.' }

Copy-Item (Join-Path $root 'LICENSE') (Join-Path $app 'LICENSE.txt')
# The runtime travels with the app, so its licence and notices do too.
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
foreach ($pack in 'microsoft.netcore.app.runtime.win-x64', 'microsoft.windowsdesktop.app.runtime.win-x64') {
    $folder = Get-ChildItem (Join-Path $packages $pack) -Directory | Sort-Object { [version]$_.Name } | Select-Object -Last 1
    $notices = Get-ChildItem $folder.FullName -File | Where-Object Name -match '^(LICENSE|THIRD-?PARTY-?NOTICES)(\.txt)?$'
    if (!$notices) { throw "No licence files in $pack" }
    $to = New-Item -ItemType Directory (Join-Path $app "licenses/$($pack -replace '\.runtime\.win-x64$')") -Force
    $notices | Copy-Item -Destination $to
}
# So does the editor of the script page.
Copy-Item (Join-Path $root 'installer/licenses/*') (Join-Path $app 'licenses') -Recurse

& $iscc /Qp "/DAppVersion=$version" "/DSourceDir=$((Resolve-Path $app).Path)" "/DOutputDir=$((Resolve-Path $release).Path)" (Join-Path $root 'installer/BerAdmin.iss')
if ($LASTEXITCODE) { throw 'Setup build failed.' }
Compress-Archive -Path $app -DestinationPath (Join-Path $release 'BerAdmin-portable-x64.zip')
$sums = foreach ($file in Get-ChildItem $release -File | Sort-Object Name) {
    '{0}  {1}' -f (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $file.Name
}
[IO.File]::WriteAllLines((Join-Path $release 'SHA256SUMS.txt'), [string[]]$sums)
Write-Output "BerAdmin $version"; $sums
