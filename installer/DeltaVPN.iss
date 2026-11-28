#define AppVersion "0.1.2"
[Setup]
AppId=DeltaVPN.Desktop
AppName=Delta VPN Desktop
AppVersion={#AppVersion}
AppPublisher=Delta VPN
DefaultDirName={autopf}\Delta VPN
DefaultGroupName=Delta VPN
OutputDir=..\artifacts
OutputBaseFilename=DeltaVPN-Setup-{#AppVersion}-x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\DeltaVPN\DeltaVPN.ico
UninstallDisplayIcon={app}\DeltaVPN.exe
CloseApplications=yes
RestartApplications=no
[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\Delta VPN"; Filename: "{app}\DeltaVPN.exe"
Name: "{autodesktop}\Delta VPN"; Filename: "{app}\DeltaVPN.exe"; Tasks: desktopicon
Name: "{group}\Release Kill Switch (restore Internet)"; Filename: "{app}\core\DeltaGuard.exe"; Parameters: "off"; WorkingDir: "{app}";
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"
[Run]
; Use the Windows shell so the requireAdministrator manifest can request UAC.
Filename: "{app}\DeltaVPN.exe"; Description: "Launch Delta VPN"; WorkingDir: "{app}"; Verb: "runas"; Flags: shellexec nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\core\DeltaGuard.exe"; Parameters: "off"; Flags: runhidden waituntilterminated; RunOnceId: "DeltaGuardOff"
