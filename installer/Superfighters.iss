; Superfighters Remake - Inno Setup 6 Windows Installer Script
; Compiles alongside the portable build via:
;   ISCC.exe /DAppVersion=1.0.0-rc1 /DSourceDir=..\publish\Superfighters-v1.0.0-rc1-win-x64 installer\Superfighters.iss
;
; Installed copies omit portable.flag so saves, keybindings, mods, and logs are written cleanly to:
;   %LOCALAPPDATA%\SuperfightersRemake\

#ifndef AppVersion
  #define AppVersion "1.0.0-rc1"
#endif

#ifndef SourceDir
  #define SourceDir "..\publish\Superfighters-v1.0.0-rc1-win-x64"
#endif

#define AppName "Superfighters Remake"
#define AppExeName "Superfighters.exe"
#define AppPublisher "Superfighters Remake Project"
#define AppURL "https://github.com/nuvim/remake-superfighters"

[Setup]
AppId={{8D6D4A2E-9F1B-4C72-A93D-5E2B7A140F91}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} v{#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}
AppUpdatesURL={#AppURL}
DefaultDirName={autopf}\Superfighters Remake
DefaultGroupName={#AppName}
AllowNoIcons=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\publish
OutputBaseFilename=Superfighters-v{#AppVersion}-Setup-win-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExeName}

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Exclude portable.flag and runtime user artifacts so installed mode automatically uses %LOCALAPPDATA%\SuperfightersRemake\
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "portable.flag,logs\*,keybindings.json,savegame.json,stage_progress.json,telemetria_ultima_sessao.txt"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"
Name: "{group}\{#AppName} Character Studio (.SVG)"; Filename: "{app}\{#AppExeName}"; Parameters: "--studio"; WorkingDir: "{app}"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(AppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
