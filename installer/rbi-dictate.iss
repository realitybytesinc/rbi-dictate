; rbi-dictate installer (Inno Setup 6).
; Per-user install: no admin rights needed. On first launch the app sets up the rest itself
; (picks models for the PC's GPU, installs Ollama, downloads the models).
;
; Build:  iscc /DAppVersion=1.2.3 /DSourceDir=..\publish\rbi-dictate installer\rbi-dictate.iss
;
; Silent install (e.g. from an RMM tool, run as the signed-in user, not SYSTEM):
;   rbi-dictate-setup.exe /VERYSILENT /SUPPRESSMSGBOXES
;   add /MERGETASKS="!startup" to skip "start with Windows".
; Silent uninstall:
;   "%LOCALAPPDATA%\Programs\rbi-dictate\unins000.exe" /VERYSILENT

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\rbi-dictate"
#endif

[Setup]
AppId={{8C3F6E2A-5B1D-4F7A-9E2C-7D4B1A6F3E90}
AppName=rbi-dictate
AppVersion={#AppVersion}
AppVerName=rbi-dictate {#AppVersion}
AppPublisher=Reality Bytes
DefaultDirName={localappdata}\Programs\rbi-dictate
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=rbi-dictate-setup
SetupIconFile=..\src\RbiDictate.App\rbi-dictate.ico
UninstallDisplayIcon={app}\rbi-dictate.exe
UninstallDisplayName=rbi-dictate
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Messages]
FinishedLabel=rbi-dictate is installed.%n%nIt will now download its speech and AI models (a few GB, one time). Look for the microphone icon in the notification area; you'll get a notification when it's ready.%n%nThen hold Ctrl + Windows key and talk.

[Tasks]
Name: "startup"; Description: "Start rbi-dictate when I sign in to Windows"; GroupDescription: "Options:"

[InstallDelete]
; Clear old native runtimes so an upgrade never mixes GPU library versions.
Type: filesandordirs; Name: "{app}\runtimes"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "company-defaults.json"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{userprograms}\rbi-dictate"; Filename: "{app}\rbi-dictate.exe"; Comment: "Voice dictation"
Name: "{userstartup}\rbi-dictate"; Filename: "{app}\rbi-dictate.exe"; Tasks: startup

[Run]
; No skipifsilent: a silent install also starts the app, so setup continues on its own.
Filename: "{app}\rbi-dictate.exe"; Description: "Start rbi-dictate now"; Flags: nowait postinstall

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM rbi-dictate.exe"; Flags: runhidden; RunOnceId: "StopApp"

[UninstallDelete]
; Downloaded speech models and logs. Settings and history in %APPDATA%\rbi-dictate are kept.
; Ollama is a separate app (Settings > Apps) and is not removed.
Type: filesandordirs; Name: "{localappdata}\rbi-dictate"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  { Close a running copy so its files can be replaced during an upgrade. }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM rbi-dictate.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
  Result := '';
end;
