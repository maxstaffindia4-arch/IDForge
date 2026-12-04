; IDForge installer script for Inno Setup 7
; Build: ISCC.exe installer\idforge.iss

#define MyAppName "IDForge"
#define MyAppVersion "1.3.0"
#define MyAppPublisher "IDForge"
#define MyAppExeName "IDForge.exe"

[Setup]
AppId={{8F3A2C1D-9B4E-4F6A-A7C5-2D8E1F0B3A6C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=IDForge-Setup-{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
SetupIconFile=..\src\IDForge\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional icons:"

[Files]
Source: "installed.marker"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\idforge\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,crash.log,idcard.db,idcard.db-wal,idcard.db-shm,idcard.db-journal,settings.json,config.json,clean-exit.txt,newcard_draft.json,batch_*.log,photos\*,cards\*,backups\*,output\*"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent
