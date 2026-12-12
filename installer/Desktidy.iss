; Desktidy 安裝程式（Inno Setup 6）
;
; 目前使用者安裝，不需要管理員權限：裝到 %LocalAppData%\Programs\Desktidy。
; 建置（先 dotnet publish 到 publish\Desktidy，見 README 或 .github\workflows\build.yml）：
;   "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" /DAppVersion=1.5.0 installer\Desktidy.iss
;
; 升級與解除安裝前會先執行 Desktidy.exe --exit，讓執行中的程式還原桌面圖示後自行結束，
; 避免使用者的桌面變成一片空白。

#ifndef AppVersion
  #define AppVersion "1.5.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\Desktidy"
#endif
#define AppName "Desktidy"
#define AppExe "Desktidy.exe"
#define AppPublisher "toyakyo"
#define AppMutex "Desktidy.SingleInstance"

[Setup]
; AppId 決定「同一個程式」：之後的版本必須沿用，才會被視為升級
AppId={{2DDF908D-1935-4651-A5D8-58B3B26DE011}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/toyakyo/desktidy
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} 安裝程式
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
UsePreviousAppDir=yes
MinVersion=10.0.17763
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename={#AppName}-{#AppVersion}-setup
SetupIconFile=..\src\Desktidy\Assets\desktidy.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
; 不讓安裝程式用 Restart Manager 直接關掉 Desktidy（那樣桌面圖示會一直隱藏），改在 PrepareToInstall 用 --exit
CloseApplications=no
RestartApplications=no
ShowLanguageDialog=no
; 授權條款尚未決定，決定後放 LICENSE 並取消下一行註解
;LicenseFile=..\LICENSE
; 程式碼簽章尚未設定：決定憑證 / 服務後，在 ISCC 加 /S 參數並取消下兩行註解
;SignTool=signtool
;SignedUninstaller=yes

[Languages]
#if FileExists(CompilerPath + "Languages\ChineseTraditional.isl")
Name: "zh_TW"; MessagesFile: "compiler:Languages\ChineseTraditional.isl"
#else
Name: "en"; MessagesFile: "compiler:Default.isl"
#endif

[Tasks]
Name: "startup"; Description: "開機時自動啟動 Desktidy"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autoprograms}\{#AppName} 還原桌面圖示"; Filename: "{app}\{#AppExe}"; Parameters: "--restore"; Comment: "Desktidy 被強制結束、桌面圖示沒有回來時使用"

[Registry]
; 與程式內「開機時啟動」勾選項使用同一個值
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"""; Flags: uninsdeletevalue; Tasks: startup

[Run]
; runasoriginaluser：即使安裝程式被提權，Desktidy 也以一般權限啟動（否則從群組開啟的程式都會是管理員權限）
Filename: "{app}\{#AppExe}"; Description: "立即啟動 Desktidy"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{app}\{#AppExe}"; Parameters: "--exit"; Flags: runhidden waituntilterminated; RunOnceId: "DesktidyExit"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';

function IsDesktidyRunning(): Boolean;
begin
  Result := CheckForMutexes('{#AppMutex}');
end;

{ 請執行中的 Desktidy 還原桌面圖示並結束 }
procedure RequestExit(const Exe: String);
var
  Code: Integer;
begin
  if FileExists(Exe) then
    Exec(Exe, '--exit', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not IsDesktidyRunning() then exit;

  { 先用已安裝的版本，再用這次要裝的新版（執行中的是其他位置的 1.5 以後版本時也能結束） }
  RequestExit(ExpandConstant('{app}\{#AppExe}'));
  if IsDesktidyRunning() then
  begin
    try
      ExtractTemporaryFile('{#AppExe}');
      RequestExit(ExpandConstant('{tmp}\{#AppExe}'));
    except
      Log('無法以新版執行 --exit：' + GetExceptionMessage());
    end;
  end;

  { 1.4 以前的舊版不支援 --exit，請使用者手動結束 }
  while IsDesktidyRunning() do
  begin
    if WizardSilent() then
    begin
      Result := 'Desktidy 正在執行，請先結束後再安裝。';
      exit;
    end;
    if MsgBox('Desktidy 正在執行，無法自動結束（可能是舊版）。' + #13#10 + #13#10 +
              '請在系統匣的 Desktidy 圖示按右鍵，選「結束並還原桌面圖示」，然後按「重試」。',
              mbError, MB_RETRYCANCEL) = IDCANCEL then
    begin
      Result := '安裝已取消：Desktidy 仍在執行。';
      exit;
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    { 不論是安裝時勾選或之後在程式裡開啟，都一併移除開機啟動 }
    RegDeleteValue(HKCU, RunKey, '{#AppName}');
    RegDeleteValue(HKCU, ApprovedKey, '{#AppName}');
  end;

  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent()) then
  begin
    if MsgBox('要一併刪除 Desktidy 的設定嗎？' + #13#10 +
              '（群組位置與外觀、手動分類、顯示名稱與記錄檔）' + #13#10 + #13#10 +
              '選「否」會保留，之後重新安裝可沿用。',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      DelTree(ExpandConstant('{localappdata}\{#AppName}'), True, True, True);
      DelTree(ExpandConstant('{userappdata}\{#AppName}'), True, True, True);
    end;
  end;
end;
