; eng/build-release.ps1 supplies the verified executable, runtime, and tag version.
#define ProductName "KeyASIO"
#define InstallFolder "KeyASIO"
#if Runtime == "satori"
  #define RuntimeName "Satori GC"
#elif Runtime == "stock"
  #define RuntimeName "Stock .NET"
#else
  #error Unknown KeyASIO runtime
#endif

[Setup]
; Both runtimes update the same installation, settings and shortcuts.
AppId=Milkitic.KeyASIO.win64
AppName={#ProductName}
AppVersion={#AppVersion}
AppVerName={#ProductName} {#AppVersion} ({#RuntimeName})
VersionInfoVersion={#FileVersion}
VersionInfoProductName={#ProductName}
VersionInfoDescription={#ProductName} Setup ({#RuntimeName})
VersionInfoTextVersion={#AppVersion}
VersionInfoProductTextVersion={#AppVersion} ({#RuntimeName})
AppPublisher=Milkitic
AppPublisherURL=https://github.com/Milkitic/KeyASIO.Net
AppUpdatesURL=https://github.com/Milkitic/KeyASIO.Net/releases
SetupIconFile=..\..\src\Apps\KeyAsio\Assets\KeyAsio.ico
UninstallDisplayIcon={app}\KeyASIO.exe
; The in-app updater and appsettings.yaml need a user-writable location.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#InstallFolder}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#if VER >= 0x07000000
SetupArchitecture=x64
#endif
WizardStyle=modern
InfoBeforeFile=..\..\LICENSE
Compression=lzma2/normal
SolidCompression=yes
CloseApplications=yes

[Messages]
; GPLv3 Section 9 does not require acceptance merely to install or run the software.
WizardInfoBefore=License Information
InfoBeforeLabel=KeyASIO is free software licensed under the GNU General Public License v3.0.
InfoBeforeClickLabel=You do not need to accept this license merely to install or run KeyASIO. Click Next to continue.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#AppSource}"; DestDir: "{app}"; DestName: "KeyASIO.exe"; Flags: ignoreversion
Source: "..\..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#ProductName}"; Filename: "{app}\KeyASIO.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\{#ProductName}"; Filename: "{app}\KeyASIO.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\KeyASIO.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#ProductName}}"; Flags: nowait postinstall skipifsilent
