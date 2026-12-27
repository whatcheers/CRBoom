#ifndef BuildDir
#define BuildDir "Build\CRBoom"
#endif

[Setup]
AppId=CRBoom.Windows
AppName=CRBoom
AppVersion=Alpha 1.1
VersionInfoVersion=1.1.0.0
DefaultDirName={localappdata}\Programs\CRBoom
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
OutputDir=Release
OutputBaseFilename=CRBoom-Alpha-1.1-Setup
UninstallDisplayIcon={app}\CRBoom.exe
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: desktopicon; Description: "Create a desktop shortcut"

[Files]
Source: "{#BuildDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "Logs-*,*_BackUpThisFolder_*,*_DoNotShip"

[Icons]
Name: "{userprograms}\CRBoom"; Filename: "{app}\CRBoom.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\CRBoom"; Filename: "{app}\CRBoom.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\CRBoom.exe"; WorkingDir: "{app}"; Description: "Play CRBoom"; Flags: nowait postinstall skipifsilent
