#ifndef AppVersion
  #error AppVersion must be supplied by the build workflow
#endif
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

[Code]
function InitializeUninstall(): Boolean;
var ExitCode: Integer;
begin
  Result := Exec(ExpandConstant('{app}\core\DeltaGuard.exe'), 'off', '', SW_HIDE, ewWaitUntilTerminated, ExitCode);
  if Result then Result := ExitCode = 0;
  if not Result then MsgBox('Unable to remove Delta VPN network filters. Open Delta VPN and turn Kill Switch off before uninstalling.', mbError, MB_OK);
end;
