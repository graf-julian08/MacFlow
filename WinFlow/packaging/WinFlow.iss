; WinFlow installer (Inno Setup 6). Per-user install, no administrator rights.
#define AppVersion GetEnv("WINFLOW_VERSION")
#if AppVersion == ""
  #define AppVersion "0.1.0"
#endif

[Setup]
AppId={{6F1D8C3A-3B9E-4D6C-9C51-7A2E5B0F4D21}
AppName=WinFlow
AppVersion={#AppVersion}
AppPublisher=graf-julian08
AppPublisherURL=https://github.com/graf-julian08/MacFlow
DefaultDirName={localappdata}\Programs\WinFlow
DisableDirPage=yes
DefaultGroupName=WinFlow
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputBaseFilename=WinFlow-Setup-{#AppVersion}
OutputDir=..\artifacts
SetupIconFile=..\src\WinFlow.App\Assets\WinFlow.ico
UninstallDisplayIcon={app}\WinFlow.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
LicenseFile=..\LICENSE
CloseApplications=yes
RestartApplications=no

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\docs\LICENSES.md"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\WinFlow"; Filename: "{app}\WinFlow.exe"; Comment: "Drag files and hold Shift, Ctrl or Alt"

[Run]
Filename: "{app}\WinFlow.exe"; Description: "Start WinFlow now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{cmd}"; Parameters: "/C taskkill /IM WinFlow.exe /F"; Flags: runhidden; RunOnceId: "StopWinFlow"

[Registry]
; WinFlow registers its own per-user autostart entry; remove it on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "WinFlow"; Flags: uninsdeletevalue dontcreatekey

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\WinFlow"
