; Built by scripts/package.ps1: ISCC /DAppVersion=1.2.3 packaging\windows\installer.iss
; Installs per user, so it needs no admin rights.

[Setup]
; Never change AppId: it is how Windows recognises an existing install when updating.
AppId=io.vasitos.achievement-helper
AppName=Achievement Helper
AppVersion={#AppVersion}
AppPublisher=Vasitos
; SignPath only signs files whose product name and version match the app.
VersionInfoVersion={#AppVersion}
VersionInfoProductTextVersion={#AppVersion}
AppPublisherURL=https://github.com/Vasitos/AchievementHelper
DefaultDirName={localappdata}\Programs\Achievement Helper
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=..\..\src\AchievementHelper\Assets\app_icon.ico
UninstallDisplayIcon={app}\AchievementHelper.exe
RestartApplications=no
Compression=lzma2
SolidCompression=no
WizardStyle=modern
OutputDir=..\..\dist
OutputBaseFilename=AchievementHelper-Setup-x64

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\..\dist\app\AchievementHelper.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Achievement Helper"; Filename: "{app}\AchievementHelper.exe"
Name: "{autodesktop}\Achievement Helper"; Filename: "{app}\AchievementHelper.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\AchievementHelper.exe"; Description: "{cm:LaunchProgram,Achievement Helper}"; Flags: nowait postinstall skipifsilent unchecked
