; 한/영 토글러 설치 스크립트 (Inno Setup 6)
;
; build.ps1 이 아래 값들을 /D 로 넘겨준다. 직접 컴파일할 때는 기본값이 쓰인다.
;   ISCC.exe installer\HangulToggler.iss /DSourceDir=..\dist\HangulToggler-win-x64 /DAppVersion=1.0.0

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\dist\HangulToggler-win-x64"
#endif

#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

#ifndef ArchSuffix
  #define ArchSuffix "win-x64"
#endif

; 자체 포함(self-contained) 빌드를 담을 때는 런타임 검사를 건너뛴다.
#ifndef SelfContained
  #define SelfContained "0"
#endif

#define AppName "한/영 토글러"
#define AppExeName "HangulToggler.exe"
#define AppPublisher "HangulToggler"
#define AppUrl "https://github.com/soomtong/hangul-toggler"

[Setup]
AppId={{9C4A1E22-6D4B-4C2E-9E5A-2B7F1D0C8A31}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}
AppUpdatesURL={#AppUrl}
VersionInfoVersion={#AppVersion}

DefaultDirName={autopf}\HangulToggler
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
AllowNoIcons=yes

; 관리자 권한 없이 사용자 단위로 설치한다. 트레이 앱이라 시스템 전역 설치가 필요 없다.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

; 실행 중이면 설치/제거 전에 종료를 안내한다. Program.cs 의 단일 인스턴스 뮤텍스와 같은 이름.
AppMutex=Local\HangulToggler.SingleInstance
CloseApplications=yes
RestartApplications=no

OutputDir={#OutputDir}
OutputBaseFilename=HangulToggler-{#AppVersion}-{#ArchSuffix}-setup
SetupIconFile=..\src\HangulToggler.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}

Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible arm64

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
korean.AutoStartTask=Windows 시작 시 자동 실행
korean.DesktopIconTask=바탕 화면에 바로 가기 만들기
korean.LaunchAfterInstall={#AppName} 실행
korean.RuntimeMissing=이 프로그램은 .NET 10 데스크톱 런타임이 필요합니다.%n%n지금 다운로드 페이지를 여시겠습니까?
english.AutoStartTask=Start automatically when Windows starts
english.DesktopIconTask=Create a desktop shortcut
english.LaunchAfterInstall=Launch {#AppName}
english.RuntimeMissing=This application requires the .NET 10 Desktop Runtime.%n%nOpen the download page now?

[Tasks]
Name: "autostart"; Description: "{cm:AutoStartTask}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion isreadme

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Registry]
; 앱의 트레이 메뉴도 같은 값을 쓴다. 설치 시 켜 두면 메뉴에도 체크되어 보인다.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; \
    ValueName: "HangulToggler"; ValueData: """{app}\{#AppExeName}"""; \
    Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchAfterInstall}"; \
    Flags: nowait postinstall skipifsilent

[UninstallDelete]
; 사용자 설정은 남긴다. 재설치 시 그대로 이어 쓰도록.
Type: dirifempty; Name: "{app}"

[Code]
function DesktopRuntimeInstalled(): Boolean;
var
  Root: String;
  Rec: TFindRec;
begin
  Result := False;

  Root := ExpandConstant('{commonpf}\dotnet\shared\Microsoft.WindowsDesktop.App');
  if not DirExists(Root) then
    Root := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App');
  if not DirExists(Root) then
    Exit;

  if FindFirst(Root + '\*', Rec) then
  try
    repeat
      if (Rec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
      begin
        if Copy(Rec.Name, 1, 3) = '10.' then
        begin
          Result := True;
          Break;
        end;
      end;
    until not FindNext(Rec);
  finally
    FindClose(Rec);
  end;
end;

function InitializeSetup(): Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;

  if '{#SelfContained}' = '1' then
    Exit;

  if DesktopRuntimeInstalled() then
    Exit;

  if MsgBox(ExpandConstant('{cm:RuntimeMissing}'), mbConfirmation, MB_YESNO) = IDYES then
  begin
    ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/10.0',
      '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
  end;

  Result := False;
end;
