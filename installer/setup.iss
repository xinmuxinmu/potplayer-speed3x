#ifndef AppVersion
  #error AppVersion is required
#endif
#ifndef PayloadDir
  #error PayloadDir is required
#endif
#ifndef OutputPath
  #error OutputPath is required
#endif
#define ProductName "potplayer-speed3x"
#define HelperHash GetSHA256OfFile(PayloadDir + "\potplayer-speed3x.exe")
#ifdef TestHelperHash
  #ifndef TestRoot
    #error TestHelperHash is allowed only in an isolated test build
  #endif
#endif
#ifdef TestRoot
  #define ProductId "potplayer-speed3x-isolated-test"
  #define ProductTitle "potplayer-speed3x 隔离安装测试"
  #define InstallDir TestRoot + "\installed"
  #define SetupName "potplayer-speed3x-Setup-" + AppVersion + "-TEST"
#else
  #define ProductId "potplayer-speed3x"
  #define ProductTitle ProductName
  #define InstallDir "{localappdata}\Programs\potplayer-speed3x"
  #define SetupName "potplayer-speed3x-Setup-" + AppVersion
#endif

[Setup]
AppId={#ProductId}
AppName={#ProductTitle}
AppVersion={#AppVersion}
AppPublisher=potplayer-speed3x contributors
AppPublisherURL=https://github.com/xinmuxinmu/potplayer-speed3x
AppSupportURL=https://github.com/xinmuxinmu/potplayer-speed3x/issues
DefaultDirName={#InstallDir}
DisableDirPage=yes
DisableProgramGroupPage=yes
#ifdef TestRoot
UsePreviousAppDir=no
UsePreviousTasks=no
#endif
PrivilegesRequired=lowest
MinVersion=10.0
OutputDir={#OutputPath}
OutputBaseFilename={#SetupName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupLogging=yes
LicenseFile={#PayloadDir}\LICENSE
UninstallDisplayIcon={app}\potplayer-speed3x.exe
CloseApplications=no
RestartApplications=no
Uninstallable=yes
SetupMutex=potplayer-speed3x-setup
VersionInfoVersion={#AppVersion}.0
VersionInfoDescription=potplayer-speed3x 安装程序
InfoBeforeFile={#PayloadDir}\install-info.txt

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "登录 Windows 后自动启动"; GroupDescription: "启动选项"

[Files]
Source: "{#PayloadDir}\potplayer-speed3x.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{code:MenuDir}\potplayer-speed3x"; Filename: "{app}\potplayer-speed3x.exe"
Name: "{code:MenuDir}\卸载 potplayer-speed3x"; Filename: "{uninstallexe}"
Name: "{code:StartupDir}\potplayer-speed3x"; Filename: "{app}\potplayer-speed3x.exe"; Tasks: autostart

[Run]
Filename: "{app}\potplayer-speed3x.exe"; Description: "启动 potplayer-speed3x"; Flags: nowait postinstall skipifsilent

[InstallDelete]
Type: files; Name: "{code:StartupDir}\potplayer-speed3x.lnk"; Tasks: not autostart

[Code]
const
  InvalidAttributes = $FFFFFFFF;
  ReparsePoint = $400;
  QueryProcess = $1000;
  SynchronizeProcess = $100000;
  WaitSignaled = 0;
  WindowMessageOnly = -3;

function GetFileAttributes(FileName: String): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function FindWindowEx(Parent, After: HWND; ClassName: NativeInt; WindowName: String): HWND;
  external 'FindWindowExW@user32.dll stdcall';
function WindowProcess(Window: HWND; var ProcessId: Cardinal): Cardinal;
  external 'GetWindowThreadProcessId@user32.dll stdcall';
function OpenProcess(Access: Cardinal; InheritHandle: Boolean; ProcessId: Cardinal): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function QueryImage(Process: THandle; Flags: Cardinal; Name: String; var Size: Cardinal): Boolean;
  external 'QueryFullProcessImageNameW@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';
function WaitProcess(Handle: THandle; Milliseconds: Cardinal): Cardinal;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function PostMessage(Window: HWND; MessageId: Cardinal; WParam, LParam: NativeInt): Boolean;
  external 'PostMessageW@user32.dll stdcall';

function StartupDir(Param: String): String;
begin
#ifdef TestRoot
  Result := '{#TestRoot}\startup';
#else
  Result := ExpandConstant('{userstartup}');
#endif
end;

function MenuDir(Param: String): String;
begin
#ifdef TestRoot
  Result := '{#TestRoot}\menu';
#else
  Result := ExpandConstant('{userprograms}\potplayer-speed3x');
#endif
end;

function PlainPath(Path: String): Boolean;
var Parent: String; Attr: Cardinal;
begin
  Result := False;
  Path := ExpandFileName(Path);
  if (Length(Path) < 4) or (Copy(Path, 1, 2) = '\\') then exit;
  while Length(Path) > 3 do begin
    Attr := GetFileAttributes(Path);
    if (Attr <> InvalidAttributes) and ((Attr and ReparsePoint) <> 0) then exit;
    Parent := ExtractFileDir(Path);
    if Parent = Path then exit;
    Path := Parent;
  end;
  Result := True;
end;

function KnownHash(Hash: String): Boolean;
begin
  Result := SameText(Hash, '{#HelperHash}') or
    SameText(Hash, '2250497FD72A10E5B4E9706E45D7985DFA54C8A36A03A3E60FC2E9831500BD8A');
#ifdef TestHelperHash
  Result := Result or SameText(Hash, '{#TestHelperHash}');
#endif
end;

function KnownFile(Path: String): Boolean;
begin
  Result := FileExists(Path) and PlainPath(Path);
  if Result then Result := KnownHash(GetSHA256OfFile(Path));
end;

function StopAt(Path: String): Boolean;
var Window, After: HWND; Pid, Size: Cardinal; Process: THandle; Image: String;
begin
  Result := True;
  if not FileExists(Path) then exit;
  if not KnownFile(Path) then begin Result := False; exit; end;
  After := 0;
  repeat
      Window := FindWindowEx(WindowMessageOnly, After, 0, 'potplayer-speed3x');
      if Window <> 0 then begin
        After := Window;
        WindowProcess(Window, Pid);
        Process := OpenProcess(QueryProcess or SynchronizeProcess, False, Pid);
        if Process = 0 then begin Result := False; exit; end;
        begin
          try
            Size := 32768;
            Image := StringOfChar(#0, Size);
            if QueryImage(Process, 0, Image, Size) then begin
              SetLength(Image, Size);
              if SameText(ExpandFileName(Image), ExpandFileName(Path)) then begin
                if not KnownFile(Path) then begin Result := False; exit; end;
                if not PostMessage(Window, $312, 1, 0) then begin Result := False; exit; end;
                if WaitProcess(Process, 4000) <> WaitSignaled then begin Result := False; exit; end;
              end;
            end else begin Result := False; exit; end;
          finally
            CloseHandle(Process);
          end;
        end;
      end;
  until Window = 0;
end;

function ValidatePaths: Boolean;
begin
  Result := SameText(ExpandFileName(ExpandConstant('{app}')),
    ExpandFileName(ExpandConstant('{#InstallDir}'))) and
    PlainPath(ExpandConstant('{app}')) and PlainPath(StartupDir('')) and
    PlainPath(MenuDir('')) and
    PlainPath(ExpandConstant('{app}\potplayer-speed3x.exe')) and
    PlainPath(ExpandConstant('{app}\README.md')) and
    PlainPath(ExpandConstant('{app}\LICENSE')) and
    PlainPath(ExpandConstant('{app}\unins000.exe')) and
    PlainPath(ExpandConstant('{app}\unins000.dat')) and
    PlainPath(StartupDir('') + '\potplayer-speed3x.lnk') and
    PlainPath(MenuDir('') + '\potplayer-speed3x.lnk') and
    PlainPath(MenuDir('') + '\卸载 potplayer-speed3x.lnk');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Target: String;
begin
  Result := '';
  if not ValidatePaths then begin
    Result := '安装路径包含链接或与默认位置不同，已停止安装。请使用默认的本地安装位置。'; exit;
  end;
  Target := ExpandConstant('{app}\potplayer-speed3x.exe');
  if FileExists(Target) and not KnownFile(Target) then begin
    Result := '安装目录中存在无法识别的同名程序，已保留原文件。请先核对该文件。'; exit;
  end;
  if not StopAt(Target) then begin Result := '倍速助手尚未退出。请用托盘菜单退出助手，再重试安装。播放器可以保持运行。'; exit; end;
#ifndef TestRoot
  if CheckForMutexes('Local\potplayer-speed3x') then
    Result := '其它位置的倍速助手仍在运行。请先退出该助手，再重试安装。播放器可以保持运行。';
#endif
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then begin
    if not ValidatePaths then RaiseException('卸载路径包含链接或与安装位置不一致，已停止卸载。');
    if not StopAt(ExpandConstant('{app}\potplayer-speed3x.exe')) then
      RaiseException('无法正常退出倍速助手，已停止卸载。请用托盘菜单退出助手后重试。');
  end;
end;
