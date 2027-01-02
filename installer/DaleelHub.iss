; Daleel Hub — Inno Setup 6 installer script.
; Build: "C:\Users\<you>\AppData\Local\Programs\Inno Setup 6\ISCC.exe" installer\DaleelHub.iss
; The payload is the self-contained single-file publish (publish\DaleelHub.exe).
; Output lands in dist\Daleel-Hub-Setup-<version>.exe next to the repo root.

#ifndef AppExe
  #define AppExe "..\publish\DaleelHub.exe"
#endif
#define AppName "دَليل — Daleel Hub"
#define AppVersion "2.1.4"
#define AppPublisher "فريق دَليل"
#define AppExeName "DaleelHub.exe"

[Setup]
; Fixed AppId so upgrades and uninstall find the same installation. Do not regenerate.
AppId={{D4A1E7B2-9C3F-4E6A-B8D5-1F2C3E4A5B6C}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}.0
VersionInfoDescription=مثبّت {#AppName}
VersionInfoCompany={#AppPublisher}
DefaultDirName={autopf}\Daleel Hub
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableWelcomePage=no
; Per-user install (%LOCALAPPDATA%\Programs\Daleel Hub): no UAC, and the in-app
; self-updater can overwrite the exe without elevation.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=Daleel-Hub-Setup-{#AppVersion}
SetupIconFile=..\Assets\daleel.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}
WizardImageFile=wizard-image.bmp
WizardSmallImageFile=wizard-small.bmp
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
MinVersion=10.0.17763

[Languages]
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
arabic.CreateDesktopIcon=إنشاء اختصار على سطح المكتب
english.CreateDesktopIcon=Create a desktop shortcut

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce

[InstallDelete]
; Remove executables / shortcuts from the pre-DaleelHub branding so upgrades never leave two launchers.
Type: files; Name: "{app}\GTA6-Saudi-Arabic-Launcher.exe"
Type: files; Name: "{userdesktop}\GTA6-Saudi-Arabic-Launcher.lnk"
Type: files; Name: "{userdesktop}\GTA6 Saudi Arabic Launcher.lnk"
Type: filesandordirs; Name: "{userprograms}\GTA6-Saudi-Arabic-Launcher"
Type: filesandordirs; Name: "{userprograms}\GTA6 Saudi Arabic Launcher"

[UninstallDelete]
Type: files; Name: "{app}\GTA6-Saudi-Arabic-Launcher.exe"

[Files]
Source: "{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
