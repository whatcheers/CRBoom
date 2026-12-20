[Setup]
AppId=CRBoom.Windows
AppName=CRBoom
AppVersion=Alpha .01
DefaultDirName={localappdata}\Programs\CRBoom
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
OutputDir=Release
OutputBaseFilename=CRBoom-Setup
UninstallDisplayIcon={app}\CRBoom.exe
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: desktopicon; Description: "Create a desktop shortcut"

[Files]
Source: "Build\CRBoom\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "Logs-*,*_BackUpThisFolder_*,*_DoNotShip"

[Icons]
Name: "{userprograms}\CRBoom"; Filename: "{app}\CRBoom.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\CRBoom"; Filename: "{app}\CRBoom.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\CRBoom.exe"; WorkingDir: "{app}"; Description: "Play CRBoom"; Flags: nowait postinstall skipifsilent
