; The installer. Built by tools/build-installer.ps1 with Inno Setup 6.
; Installs for one user, without administrator rights. Settings live in %LOCALAPPDATA%\LinkBraid and are never touched.
; A PC without .NET 10 gets it from Microsoft while the setup runs. The Net... values describe it and come from the build script.
#define Name "LinkBraid"
#define Files "..\dist\installer-files"
#define Version RemoveFileExt(GetVersionNumbersString(AddBackslash(SourcePath) + Files + "\LinkBraid.exe"))
#define NetUrl "https://builds.dotnet.microsoft.com/dotnet"

[Setup]
AppId={#Name}
AppName={#Name}
AppVersion={#Version}
AppVerName={#Name} {#Version}
AppPublisher={#Name}
VersionInfoVersion={#Version}
DefaultDirName={autopf}\{#Name}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
DisableProgramGroupPage=yes
WizardStyle=modern dynamic
SetupIconFile=..\src\LinkBraid.App\Assets\LinkBraid.ico
WizardSmallImageFile=..\docs\logo.png
WizardSmallImageFileDynamicDark=..\docs\logo.png
UninstallDisplayIcon={app}\LinkBraid.exe
OutputDir=..\dist
OutputBaseFilename={#Name}-Setup
Compression=lzma2/max
SolidCompression=yes
; To unpack Microsoft's .zip files.
ArchiveExtraction=full
; LinkBraid has to put the Windows settings back before it closes, so it is asked below. Windows' own way of closing apps can cut that short.
CloseApplications=no
RestartApplications=no

[Files]
Source: "{#Files}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\{#Name}"; Filename: "{app}\LinkBraid.exe"

[Run]
Filename: "{app}\LinkBraid.exe"; Description: "Open {#Name}"; Flags: nowait postinstall skipifsilent
; A silent update opens it again, only if it was open before. In the tray, unless LinkBraid itself started the update from its window.
Filename: "{app}\LinkBraid.exe"; Parameters: "{code:Reopened}"; Flags: nowait skipifnotsilent; Check: WasOpen

[UninstallRun]
; After a crash the proxy setting could still point at LinkBraid. Without LinkBraid, nothing would ever put it back.
Filename: "{app}\LinkBraid.exe"; Parameters: "--restore"; RunOnceId: "Restore"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\dotnet"
Type: filesandordirs; Name: "{app}\dotnet-new"
; Ookla's program, which LinkBraid downloads for its speed test. The settings beside it stay.
Type: filesandordirs; Name: "{localappdata}\LinkBraid\speedtest"
; Made for .NET, before the setup makes it itself.
Type: dirifempty; Name: "{app}"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  QuitSignal = 'Local\LinkBraid.Quit';
var
  Open, Unpacked: Boolean;
  Page: TDownloadWizardPage;
  Unpack: TOutputProgressWizardPage;

function OpenEvent(Access: DWORD; Inherit: BOOL; Name: String): THandle; external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Event: THandle): BOOL; external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL; external 'CloseHandle@kernel32.dll stdcall';

function WasOpen: Boolean;
begin
  Result := Open;
end;

function Reopened(Param: String): String;
begin
  if ExpandConstant('{param:WINDOW|0}') = '1' then Result := '' else Result := '--tray';
end;

{ LinkBraid holds this name from its start until it has put the Windows settings back. }
function Running(Ask: Boolean): Boolean;
var
  Event: THandle;
begin
  Event := OpenEvent($100002, False, QuitSignal);
  Result := Event <> 0;
  if not Result then Exit;
  if Ask then SetEvent(Event);
  CloseHandle(Event);
end;

{ Its helper and its watchdog are the same file, and end a moment after it. }
function InUse: Boolean;
var
  Exe: String;
begin
  Exe := ExpandConstant('{app}\LinkBraid.exe');
  Result := False;
  if not FileExists(Exe) then Exit;
  try
    TFileStream.Create(Exe, fmOpenReadWrite or fmShareExclusive).Free;
  except
    Result := True;
  end;
end;

function CloseLinkBraid: Boolean;
var
  I: Integer;
begin
  Running(True);
  for I := 1 to 120 do begin
    Result := not Running(False) and not InUse;
    if Result then Exit;
    Sleep(250);
  end;
end;

{ Whether this folder of .NET holds a finished 10.0 of the given part, and not a preview. Any will do, or only Wanted. }
function NetIn(Root, Part, Wanted: String): Boolean;
var
  Found: TFindRec;
begin
  Result := False;
  if not FindFirst(AddBackslash(Root) + 'shared\' + Part + '\10.0.*', Found) then Exit;
  try
    repeat
      if (Pos('-', Found.Name) = 0) and ((Wanted = '') or (Found.Name = Wanted)) and FileExists(AddBackslash(Root) + 'shared\' + Part + '\' + Found.Name + '\' + Part + '.deps.json') then Result := True;
    until Result or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

{ The .NET that all apps share, which Windows keeps up to date. /NETROOT= looks in another folder, so the check can act as a PC without one. }
function SharedNet: Boolean;
var
  Root: String;
begin
  Root := ExpandConstant('{param:NETROOT|}');
  if (Root = '') and not RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Root) then Root := ExpandConstant('{commonpf64}\dotnet');
  Result := NetIn(Root, 'Microsoft.NETCore.App', '') and NetIn(Root, 'Microsoft.WindowsDesktop.App', '');
end;

{ A copy that is only LinkBraid's own, for a PC without a shared one. It needs no administrator, and is replaced when there is a newer one. }
function OwnNet(Wanted: String): Boolean;
var
  Root: String;
begin
  Root := ExpandConstant('{app}\dotnet');
  Result := NetIn(Root, 'Microsoft.NETCore.App', Wanted) and NetIn(Root, 'Microsoft.WindowsDesktop.App', Wanted);
end;

function NeedsNet: Boolean;
begin
  Result := not OwnNet('{#NetVersion}') and (DirExists(ExpandConstant('{app}\dotnet')) or not SharedNet);
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := MemoDirInfo + NewLine + NewLine + 'What gets installed:' + NewLine + Space + 'LinkBraid {#Version}, from this file' + NewLine + Space + 'Microsoft .NET {#NetVersion}';
  if NeedsNet then Result := Result + ', a download of {#NetMB} MB from Microsoft' else Result := Result + ' is on this PC already';
end;

procedure InitializeWizard;
begin
  Page := CreateDownloadPage('Getting Microsoft .NET', 'LinkBraid needs it, and this PC doesn''t have it yet. It comes straight from Microsoft.', nil);
  Unpack := CreateOutputProgressPage('Getting Microsoft .NET', 'Unpacking what was downloaded.');
end;

function Unpacking(const ArchiveName, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  if ProgressMax > 0 then Unpack.SetProgress(Progress * 1000 div ProgressMax, 1000);
  Result := True;
end;

{ Puts .NET beside the one in use, while an older LinkBraid still runs. Returns what makes installing pointless, or nothing. }
function Fetch: String;
var
  Fresh: String;
begin
  Result := '';
  if not NeedsNet then Exit;
  Fresh := ExpandConstant('{app}\dotnet-new');
  Page.Clear;
  Page.Add('{#NetUrl}/{#NetPath}', 'dotnet.zip', '{#NetHash}');
  Page.Add('{#NetUrl}/{#DesktopPath}', 'desktop.zip', '{#DesktopHash}');
  Page.Show;
  try
    try
      Page.Download;
    except
      if Page.AbortedByUser then Result := 'The download was stopped.' else Result := GetExceptionMessage;
    end;
  finally
    Page.Hide;
  end;
  if Result = '' then begin
    Unpack.Show;
    try
      try
        DelTree(Fresh, True, True, True);
        if not ForceDirectories(Fresh) then RaiseException('The folder ' + Fresh + ' could not be made.');
        ExtractArchive(ExpandConstant('{tmp}\dotnet.zip'), Fresh, '', True, @Unpacking);
        ExtractArchive(ExpandConstant('{tmp}\desktop.zip'), Fresh, '', True, @Unpacking);
        Unpacked := True;
      except
        Result := GetExceptionMessage;
        DelTree(Fresh, True, True, True);
      end;
    finally
      Unpack.Hide;
    end;
  end;
  { An older copy still does, and the next update tries again. }
  if OwnNet('') then Result := '';
  if Result <> '' then
    Result := 'LinkBraid needs Microsoft .NET, and that could not be added. Nothing was changed. Check the internet connection and run this setup again.' + #13#10#13#10 + Result;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Folder: String;
begin
  Result := Fetch;
  if Result <> '' then Exit;
  Open := Running(False);
  if not CloseLinkBraid then begin
    Result := 'LinkBraid did not close. Right-click its icon next to the clock, choose Quit, and try again.';
    Exit;
  end;
  if not Unpacked then Exit;
  Folder := ExpandConstant('{app}\dotnet');
  if DirExists(Folder) and not DelTree(Folder, True, True, True) or not RenameFile(Folder + '-new', Folder) then
    Result := 'The new .NET could not be put in place. Something may be using ' + Folder + '. Restart Windows and run this setup again.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { Whoever let LinkBraid start with Windows from another folder keeps that, from here. }
  if (CurStep = ssPostInstall) and RegValueExists(HKCU, RunKey, '{#Name}') then
    RegWriteStringValue(HKCU, RunKey, '{#Name}', '"' + ExpandConstant('{app}\LinkBraid.exe') + '" --tray');
end;

function InitializeUninstall: Boolean;
begin
  Result := CloseLinkBraid;
  if not Result then
    SuppressibleMsgBox('LinkBraid did not close. Right-click its icon next to the clock, choose Quit, and try again.', mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Entry: String;
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  if RegQueryStringValue(HKCU, RunKey, '{#Name}', Entry) and (Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Entry)) > 0) then
    RegDeleteValue(HKCU, RunKey, '{#Name}');
  if not UninstallSilent then
    MsgBox('Your settings are still in ' + ExpandConstant('{localappdata}\LinkBraid') + '. Delete that folder if you don''t want them any more.', mbInformation, MB_OK);
end;
