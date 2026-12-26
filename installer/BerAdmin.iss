; Built by tools/Build-Release.ps1, which passes AppVersion, SourceDir and OutputDir.
[Setup]
AppId={{7C0C5B0B-5C55-4E0B-9B37-0E3E2B1B6D51}
AppName=BerAdmin
AppVersion={#AppVersion}
AppVerName=BerAdmin {#AppVersion}
AppPublisher=Berkay Atağ
AppPublisherURL=https://github.com/BerkayAtag/BerAdmin
AppSupportURL=https://github.com/BerkayAtag/BerAdmin/issues
VersionInfoVersion={#AppVersion}
; Program Files by default, so a separate administrator account can start it too. "Only for me" needs no rights.
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog commandline
DefaultDirName={autopf}\BerAdmin
DisableProgramGroupPage=yes
DisableDirPage=auto
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=..\src\BerAdmin.Desktop\BerAdmin.ico
UninstallDisplayIcon={app}\BerAdmin.Desktop.exe
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename=BerAdmin-Setup

[Languages]
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\BerAdmin"; Filename: "{app}\BerAdmin.Desktop.exe"
Name: "{autodesktop}\BerAdmin"; Filename: "{app}\BerAdmin.Desktop.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\BerAdmin.Desktop.exe"; Description: "{cm:LaunchProgram,BerAdmin}"; Flags: nowait postinstall skipifsilent
