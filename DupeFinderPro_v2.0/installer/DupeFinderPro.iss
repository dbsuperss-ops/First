; Filewitch Inno Setup Script (C# + Avalonia)
; 업데이트 방식: 앱 ID가 같으면 같은 폴더에 덮어 설치하고, 설정·기록·보관함 같은 사용자 데이터는 건드리지 않는다.
; 더 높은 버전이 이미 설치되어 있으면 낮추지 않는다.

#define AppName "Filewitch"
#define AppVersion "1.2.10"
#define AppPublisher "Antigravity"
#define AppExeName "DupeFinderPro.exe"
; 앱 ID는 DupeFinderPro 때와 같다. 절대 바꾸지 말 것: 바꾸면 구버전이 업데이트되지 않고 따로 설치된다.
#define AppGuid "A1B2C3D4-E5F6-7890-ABCD-EF1234567890"
#define AppId "{{" + AppGuid + "}"

[Setup]
AppId={#AppId}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
; 이미 설치되어 있으면 그 폴더·바로 가기 선택을 그대로 쓴다.
UsePreviousAppDir=yes
UsePreviousGroup=yes
UsePreviousTasks=yes
UsePreviousLanguage=yes
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=Filewitch_v{#AppVersion}_Setup
SetupIconFile=..\src\DupeFinderPro\Assets\filewitch.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible
ArchitecturesAllowed=x64compatible
MinVersion=10.0
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}.0.0
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} Installer
PrivilegesRequired=admin
CloseApplications=yes
CloseApplicationsFilter=*.exe
RestartApplications=no

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startmenuicon"; Description: "시작 메뉴에 바로 가기 만들기"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce

[Files]
Source: "..\publish\{#AppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\DupeFinderPro.pdb"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\publish\appsettings.json"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\publish\av_libglesv2.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\libHarfBuzzSharp.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\libSkiaSharp.dll"; DestDir: "{app}"; Flags: ignoreversion
; 앱에 내장한 Pretendard 글꼴의 라이선스(SIL OFL 1.1)
Source: "..\src\DupeFinderPro\Assets\Fonts\Pretendard-LICENSE.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"
Name: "{group}\{#AppName} 제거"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(AppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{commonappdata}\{#AppPublisher}\DupeFinderPro"

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#AppGuid}_is1';

var
  InstalledVersion: String;

function ReadInstalledVersion(): String;
begin
  Result := '';
  if not RegQueryStringValue(HKLM, UninstallKey, 'DisplayVersion', Result) then
    if not RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', Result) then
      Result := '';
end;

// 점으로 나눈 버전 두 개를 비교한다. 앞이 더 높으면 1, 같으면 0, 낮으면 -1. 없는 칸은 0으로 본다.
function CompareVersions(A, B: String): Integer;
var
  PA, PB, VA, VB: Integer;
  SA, SB: String;
begin
  Result := 0;
  while (Result = 0) and ((A <> '') or (B <> '')) do
  begin
    PA := Pos('.', A);
    if PA = 0 then begin SA := A; A := ''; end
    else begin SA := Copy(A, 1, PA - 1); A := Copy(A, PA + 1, MaxInt); end;
    PB := Pos('.', B);
    if PB = 0 then begin SB := B; B := ''; end
    else begin SB := Copy(B, 1, PB - 1); B := Copy(B, PB + 1, MaxInt); end;
    VA := StrToIntDef(SA, 0);
    VB := StrToIntDef(SB, 0);
    if VA > VB then Result := 1
    else if VA < VB then Result := -1;
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  InstalledVersion := ReadInstalledVersion();
  if (InstalledVersion <> '') and (CompareVersions(InstalledVersion, '{#AppVersion}') > 0) then
  begin
    MsgBox('{#AppName} ' + InstalledVersion + '이(가) 이미 설치되어 있습니다. 이 설치 파일은 더 낮은 버전({#AppVersion})이라 설치하지 않습니다.',
      mbInformation, MB_OK);
    Result := False;
  end;
end;

procedure InitializeWizard();
begin
  // 구버전이 있으면 새로 설치가 아니라 업데이트임을 알린다. 설정·기록·보관함은 그대로 남는다.
  if InstalledVersion <> '' then
    WizardForm.WelcomeLabel2.Caption :=
      '{#AppName} ' + InstalledVersion + '이(가) 설치되어 있습니다. {#AppVersion} 버전으로 업데이트합니다.' + #13#10#13#10 +
      '설정, 작업 기록, 보관함은 그대로 남습니다. 실행 중이면 자동으로 닫고 업데이트합니다.';
end;
