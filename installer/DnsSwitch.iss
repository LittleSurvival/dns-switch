[Setup]
AppId=LittleSurvival.DnsSwitch
AppName=DNS Switch
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}.0
AppPublisher=LittleSurvival
AppPublisherURL=https://github.com/LittleSurvival/dns-switch
AppUpdatesURL=https://github.com/LittleSurvival/dns-switch/releases
DefaultDirName={localappdata}\Programs\DnsSwitch
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
AppMutex=Local\DnsSwitch.5B6937A0
SetupIconFile=..\switch.ico
UninstallDisplayIcon={app}\DnsSwitch.exe
OutputBaseFilename=installer
WizardStyle=modern
Compression=lzma2/fast
SolidCompression=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "traditionalchinese"; MessagesFile: "ChineseTraditional.isl"

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\DNS Switch"; Filename: "{app}\DnsSwitch.exe"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DNS Switch"; ValueData: """{app}\DnsSwitch.exe"" --background"; Check: StartupEnabled

[Run]
Filename: "{app}\DnsSwitch.exe"; Parameters: "--background"; Flags: nowait

[CustomMessages]
english.RestoreFailed=DNS Switch could not restore the previous DNS settings. Open DNS Switch, turn off DNS control, then retry uninstalling.
traditionalchinese.RestoreFailed=無法還原先前的 DNS 設定。請開啟 DNS Switch，關閉 DNS 控制後再解除安裝。

[Code]
const RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

function StartupEnabled: Boolean;
begin
  Result := RegValueExists(HKCU, RunKey, 'DNS Switch') or
    not FileExists(ExpandConstant('{localappdata}\DnsSwitch\settings.json'));
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  ExitCode: Integer;
  AppExe, Command: String;
begin
  AppExe := ExpandConstant('{app}\DnsSwitch.exe');
  if (Step = usUninstall) and FileExists(AppExe) then
  begin
    if not Exec(AppExe, '--prepare-uninstall', '', SW_HIDE, ewWaitUntilTerminated, ExitCode)
      or (ExitCode <> 0) then
    begin
      SuppressibleMsgBox(CustomMessage('RestoreFailed'), mbError, MB_OK, IDOK);
      Abort;
    end;
  end;
  if Step = usPostUninstall then
    if RegQueryStringValue(HKCU, RunKey, 'DNS Switch', Command) then
      if CompareText(Command, '"' + AppExe + '" --background') = 0 then
        RegDeleteValue(HKCU, RunKey, 'DNS Switch');
end;
