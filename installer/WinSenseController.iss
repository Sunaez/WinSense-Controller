; WinSenseController installer. Build it with installer/build.sh, which supplies Version, ServiceDir and DriverFile.
;
; Program files live in {app}\bin. An upgrade moves that folder aside, installs the new one and starts it. Only when the
; new service is running are the old copy, the trial version and the DualSenseXbox prototype removed. If anything fails
; or the user cancels, everything goes back to how it was.

#define Service "WinSenseController"
#define Prototype "DualSenseXbox"
#define DriverHash "89220a7865076b342892f98865f3499fb7c4cfd673159e89d352c360fd014c6a"
#define Id "{8D0B5A53-6C0E-4C8B-9C55-2A1B7B0E4F17}"

[Setup]
AppId={{#Id}
AppName=WinSenseController
AppVersion={#Version}
AppVerName=WinSenseController {#Version}
VersionInfoVersion={#Version}
DefaultDirName={autopf}\WinSenseController
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=yes
DisableReadyPage=no
PrivilegesRequired=admin
MinVersion=10.0.22000
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
UninstallFilesDir={app}\uninstall
UninstallDisplayName=WinSenseController
CloseApplications=no
SetupIconFile=..\src\WinSense.App\app.ico
UninstallDisplayIcon={app}\bin\WinSense.App.exe
SetupLogging=yes
SetupMutex=WinSenseControllerSetup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
OutputBaseFilename=WinSenseController-Setup

[Files]
; Kept on the PC too, for the Repair button. First in the list so that it can be unpacked quickly during setup.
Source: "{#DriverFile}"; DestDir: "{app}\driver"; DestName: "ViGEmBus.exe"; Flags: ignoreversion
Source: "{#ServiceDir}\*"; DestDir: "{app}\bin"; Flags: ignoreversion recursesubdirs
Source: "licences\*"; DestDir: "{app}\licences"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}\licences"; DestName: "WinSenseController.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\WinSenseController"; Filename: "{app}\bin\WinSense.App.exe"; Comment: "Status, settings and logs"

[Registry]
; Starts the tray icon for everyone who signs in. The app leaves again if that is switched off in its settings.
Root: HKLM64; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "WinSenseController"; ValueData: """{app}\bin\WinSense.App.exe"" --tray"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\bin\WinSense.App.exe"; Description: "Open WinSenseController"; Flags: postinstall nowait skipifsilent runasoriginaluser; Check: Succeeded

[Code]
type
  TServiceStatus = record
    ServiceType, State, Controls, ExitCode, SpecificCode, CheckPoint, WaitHint: Cardinal;
  end;

const
  StateStopped = 1;
  StateRunning = 4;
  StartAutomatic = 2;
  StartDisabled = 4;
  NoChange = $FFFFFFFF;
  AllAccess = $F01FF;
  { An early group that Windows starts before services without one. If a PC doesn't have it, nothing is lost. }
  EarlyGroup = 'ProfSvc_Group';

function OpenSCManager(Machine, Database, Access: Cardinal): Cardinal; external 'OpenSCManagerW@advapi32.dll stdcall';
function OpenServiceApi(Manager: Cardinal; Name: String; Access: Cardinal): Cardinal; external 'OpenServiceW@advapi32.dll stdcall';
function CloseServiceHandle(Handle: Cardinal): Boolean; external 'CloseServiceHandle@advapi32.dll stdcall';
function QueryServiceStatus(Handle: Cardinal; var Status: TServiceStatus): Boolean; external 'QueryServiceStatus@advapi32.dll stdcall';
function ControlService(Handle, Control: Cardinal; var Status: TServiceStatus): Boolean; external 'ControlService@advapi32.dll stdcall';
function StartServiceApi(Handle, Count, Args: Cardinal): Boolean; external 'StartServiceW@advapi32.dll stdcall';
function DeleteServiceApi(Handle: Cardinal): Boolean; external 'DeleteService@advapi32.dll stdcall';
function CreateServiceApi(Manager: Cardinal; Name, Display: String; Access, Kind, Start, ErrorControl: Cardinal; Path, Group: String;
  Tag, Dependencies, Account, Password: Cardinal): Cardinal; external 'CreateServiceW@advapi32.dll stdcall';
function ChangeServiceConfig(Handle, Kind, Start, ErrorControl: Cardinal; Path, Group: String;
  Tag, Dependencies, Account, Password, Display: Cardinal): Boolean; external 'ChangeServiceConfigW@advapi32.dll stdcall';

var
  Prepared, Committed, MovedAside, HadService, ServiceWasRunning, HadPrototype, PrototypeWasRunning, DriverRestart: Boolean;
  OldPath, OldVersion, Failure: String;
  OldStart, PrototypeStart: Cardinal;

{ --- Windows services --- }

function OpenOne(Name: String; var Manager: Cardinal): Cardinal;
begin
  Result := 0;
  Manager := OpenSCManager(0, 0, $F003F);
  if Manager = 0 then exit;
  Result := OpenServiceApi(Manager, Name, AllAccess);
  if Result = 0 then CloseServiceHandle(Manager);
end;

procedure CloseOne(Handle, Manager: Cardinal);
begin
  CloseServiceHandle(Handle);
  CloseServiceHandle(Manager);
end;

{ 0 when the service doesn't exist }
function ServiceState(Name: String): Cardinal;
var
  Manager, Handle: Cardinal;
  Status: TServiceStatus;
begin
  Result := 0;
  Handle := OpenOne(Name, Manager);
  if Handle = 0 then exit;
  if QueryServiceStatus(Handle, Status) then Result := Status.State;
  CloseOne(Handle, Manager);
end;

function WaitForState(Name: String; Wanted: Cardinal; Seconds: Integer): Boolean;
var
  I: Integer;
begin
  for I := 0 to Seconds * 5 do
  begin
    Result := ServiceState(Name) = Wanted;
    if Result then exit;
    Sleep(200);
  end;
end;

function StopOne(Name: String): Boolean;
var
  Manager, Handle: Cardinal;
  Status: TServiceStatus;
begin
  Handle := OpenOne(Name, Manager);
  Result := Handle = 0;
  if Result then exit;
  ControlService(Handle, 1, Status);
  CloseOne(Handle, Manager);
  Result := WaitForState(Name, StateStopped, 30);
  Log(Format('Stopping %s: %d', [Name, Ord(Result)]));
end;

function StartOne(Name: String): Boolean;
var
  Manager, Handle: Cardinal;
begin
  Result := False;
  Handle := OpenOne(Name, Manager);
  if Handle = 0 then exit;
  if not StartServiceApi(Handle, 0, 0) then
  begin
    Failure := SysErrorMessage(DLLGetLastError);
    Log(Format('Starting %s failed: %s', [Name, Failure]));
  end;
  CloseOne(Handle, Manager);
  Result := WaitForState(Name, StateRunning, 30);
end;

procedure DeleteOne(Name: String);
var
  Manager, Handle: Cardinal;
begin
  Handle := OpenOne(Name, Manager);
  if Handle = 0 then exit;
  if not DeleteServiceApi(Handle) then Log('Deleting the service failed: ' + SysErrorMessage(DLLGetLastError));
  CloseOne(Handle, Manager);
end;

function Configure(Name: String; Start: Cardinal; Path, Group: String): Boolean;
var
  Manager, Handle: Cardinal;
begin
  Result := False;
  Handle := OpenOne(Name, Manager);
  if Handle = 0 then exit;
  Result := ChangeServiceConfig(Handle, NoChange, Start, NoChange, Path, Group, 0, 0, 0, 0, 0);
  CloseOne(Handle, Manager);
end;

function ServiceKey(Name: String): String;
begin
  Result := 'SYSTEM\CurrentControlSet\Services\' + Name;
end;

function ImagePath(Name: String): String;
begin
  if not RegQueryStringValue(HKLM64, ServiceKey(Name), 'ImagePath', Result) then Result := '';
end;

function StartType(Name: String): Cardinal;
begin
  if not RegQueryDWordValue(HKLM64, ServiceKey(Name), 'Start', Result) then Result := StartAutomatic;
end;

procedure KillOurs;
var
  Code: Integer;
begin
  { The app, or a service that didn't end. Both are our own programs. The controller doesn't need the app. }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM WinSense.Service.exe /IM WinSense.App.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

procedure KillApp;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM WinSense.App.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

{ --- HidHide: only our own entries in its list of allowed programs are touched --- }

function FindIn(Folder, Pattern, Name: String; Depth: Integer): String;
var
  Found: TFindRec;
begin
  Result := '';
  if FileExists(Folder + '\' + Name) then Result := Folder + '\' + Name;
  if (Result <> '') or (Depth = 0) then exit;
  if FindFirst(Folder + '\' + Pattern, Found) then
  try
    repeat
      if (Found.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0) and (Found.Name <> '.') and (Found.Name <> '..') then
        Result := FindIn(Folder + '\' + Found.Name, '*', Name, Depth - 1);
    until (Result <> '') or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

function HidHideTool: String;
begin
  Result := '';
  if RegKeyExists(HKLM64, ServiceKey('HidHide')) then
    Result := FindIn(ExpandConstant('{commonpf64}'), 'Nefarius*', 'HidHideCLI.exe', 5);
end;

function HidHide(Tool, Params: String): String;
var
  Code, I: Integer;
  Output: TExecOutput;
begin
  Result := '';
  if not ExecAndCaptureOutput(Tool, Params, '', SW_HIDE, ewWaitUntilTerminated, Code, Output) then exit;
  for I := 0 to GetArrayLength(Output.StdOut) - 1 do Result := Result + Output.StdOut[I] + #13#10;
  Log('HidHide ' + Params + ': ' + Result);
end;

function Allowed(Tool, Path: String): Boolean;
begin
  Result := Pos(Lowercase(Path), Lowercase(HidHide(Tool, '--app-list'))) > 0;
end;

procedure Allow(Path: String);
var
  Tool: String;
begin
  if not RegKeyExists(HKLM64, ServiceKey('HidHide')) then exit;
  Tool := HidHideTool;
  if (Tool <> '') and not Allowed(Tool, Path) then HidHide(Tool, '--app-reg "' + Path + '"');
  if (Tool = '') or not Allowed(Tool, Path) then
    SuppressibleMsgBox('HidHide is installed, but WinSenseController could not be added to its allowed list. If the controller doesn''t work, open HidHide and add this under Applications:' + #13#10#13#10 + Path,
      mbInformation, MB_OK, IDOK);
end;

procedure Disallow(Path: String);
var
  Tool: String;
begin
  Tool := HidHideTool;
  if (Tool = '') or not Allowed(Tool, Path) then exit;
  if Pos('--app-unreg', HidHide(Tool, '--help')) > 0 then HidHide(Tool, '--app-unreg "' + Path + '"');
end;

{ --- Before copying files --- }

function UninstallKey: String;
begin
  Result := 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{#Id}_is1';
end;

function InitializeSetup: Boolean;
var
  Installed, Ours: Int64;
begin
  Result := True;
  if not RegQueryStringValue(HKLM64, UninstallKey, 'DisplayVersion', OldVersion) then OldVersion := '';
  if (OldVersion <> '') and StrToVersion(OldVersion, Installed) and StrToVersion('{#Version}', Ours)
    and (ComparePackedVersion(Installed, Ours) > 0) then
  begin
    SuppressibleMsgBox('A newer version (' + OldVersion + ') is already installed, so nothing was changed.', mbInformation, MB_OK, IDOK);
    Result := False;
  end;
end;

{ The page with the Install button lists everything that will change, so clicking it is the go-ahead. }
function UpdateReadyMemo(Space, NewLine, Dirs, SetupType, Components, Group, Tasks, UserInfo: String): String;
begin
  if OldVersion = '{#Version}' then Result := 'Repair WinSenseController {#Version}. '
  else if OldVersion <> '' then Result := 'Replace WinSenseController ' + OldVersion + ' with {#Version}. '
  else Result := 'Install WinSenseController {#Version}, starting with Windows. ';
  Result := Result + 'Your settings are kept.' + NewLine;
  if (OldVersion = '') and FileExists(ExpandConstant('{autopf}\WinSenseController\WinSense.Service.exe')) then
    Result := Result + NewLine + 'Remove the WinSenseController trial.' + NewLine;
  if RegKeyExists(HKLM64, ServiceKey('{#Prototype}')) then
    Result := Result + NewLine + 'Switch off the earlier DualSense service, and remove it once the new one is running. Keep DualSense-Xbox-Setup.bat: its option 1 brings it back.' + NewLine;
  if RegKeyExists(HKLM64, ServiceKey('HidHide')) then
    Result := Result + NewLine + 'Update the entry for this service in HidHide''s allowed list. No other HidHide setting is changed.' + NewLine;
  if not RegKeyExists(HKLM64, ServiceKey('ViGEmBus')) then
    Result := Result + NewLine + 'Install the ViGEmBus driver by Nefarius.' + NewLine;
  Result := Result + NewLine + 'If the new version doesn''t start, the version you have now is put back.';
end;

procedure InitializeWizard;
begin
  WizardForm.ReadyMemo.ScrollBars := ssVertical;
  WizardForm.ReadyMemo.WordWrap := True;
end;

function RunningConflicts: String;
var
  Locator, Services, Processes, Process: Variant;
  I: Integer;
  Name: String;
begin
  Result := '';
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Services := Locator.ConnectServer('.', 'root\CIMV2');
    Processes := Services.ExecQuery('SELECT Name FROM Win32_Process');
    for I := 0 to Processes.Count - 1 do
    begin
      Process := Processes.ItemIndex(I);
      Name := Process.Name;
      if (Pos('ds4windows', Lowercase(Name)) = 1) or (Pos('dsx', Lowercase(Name)) = 1) or (Pos('rewasd', Lowercase(Name)) = 1) then
        if Pos(Name, Result) = 0 then Result := Result + #13#10 + Name;
    end;
  except
    Log('Could not list programs: ' + GetExceptionMessage);
  end;
end;

function InstallDriver: String;
var
  Driver: String;
  Code: Integer;
begin
  Result := '';
  if RegKeyExists(HKLM64, ServiceKey('ViGEmBus')) then exit;
  if SuppressibleMsgBox('WinSenseController needs the ViGEmBus driver by Nefarius, which makes the virtual Xbox controller. Install it now?', mbConfirmation, MB_YESNO, IDYES) <> IDYES then
  begin
    Result := 'The ViGEmBus driver is needed, so nothing was installed.';
    exit;
  end;
  ExtractTemporaryFile('ViGEmBus.exe');
  Driver := ExpandConstant('{tmp}\ViGEmBus.exe');
  if CompareText(GetSHA256OfFile(Driver), '{#DriverHash}') <> 0 then
  begin
    Result := 'The driver file is damaged, so it was not run. Download the installer again.';
    exit;
  end;
  if not Exec(Driver, '/exenoui /qn /norestart', '', SW_SHOW, ewWaitUntilTerminated, Code) then Code := -1;
  Log(Format('Driver installer: %d', [Code]));
  if not RegKeyExists(HKLM64, ServiceKey('ViGEmBus')) and not WizardSilent then
    if not Exec(Driver, '', '', SW_SHOW, ewWaitUntilTerminated, Code) then Code := -1;
  DriverRestart := (Code = 3010) or (Code = 1641);
  if not RegKeyExists(HKLM64, ServiceKey('ViGEmBus')) then Result := 'The ViGEmBus driver could not be installed, so nothing else was changed.';
end;

function NeedRestart: Boolean;
begin
  Result := DriverRestart;
end;

function MoveAside: Boolean;
var
  Bin, Previous: String;
  I: Integer;
begin
  Bin := ExpandConstant('{app}\bin');
  Previous := Bin + '.previous';
  { Left by an upgrade that was cut off, for example by a power cut. The older copy is the one known to work. }
  if DirExists(Previous) then
  begin
    if DirExists(Bin) then DelTree(Bin, True, True, True);
    RenameFile(Previous, Bin);
  end;
  Result := not DirExists(Bin);
  if Result then exit;
  for I := 1 to 20 do
  begin
    Result := RenameFile(Bin, Previous);
    MovedAside := Result;
    if Result then exit;
    KillOurs;
    Sleep(500);
  end;
end;

procedure Restore;
begin
  if not Prepared or Committed then exit;
  Prepared := False;
  Log('Going back to how it was.');
  StopOne('{#Service}');
  KillOurs;
  if not HadService then DeleteOne('{#Service}');
  if MovedAside then
  begin
    DelTree(ExpandConstant('{app}\bin'), True, True, True);
    if not RenameFile(ExpandConstant('{app}\bin.previous'), ExpandConstant('{app}\bin')) then Log('The old copy could not be moved back.');
  end;
  if HadService then
  begin
    Configure('{#Service}', OldStart, OldPath, EarlyGroup);
    if ServiceWasRunning then StartOne('{#Service}');
  end;
  if HadPrototype then
  begin
    Configure('{#Prototype}', PrototypeStart, ImagePath('{#Prototype}'), '');
    if PrototypeWasRunning then StartOne('{#Prototype}');
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Conflicts: String;
begin
  Conflicts := RunningConflicts;
  while Conflicts <> '' do
  begin
    if SuppressibleMsgBox('Please close these programs first, or they will clash with WinSenseController:' + #13#10 + Conflicts, mbError, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY then
    begin
      Result := 'Another controller program is running, so nothing was changed.';
      exit;
    end;
    Conflicts := RunningConflicts;
  end;

  Result := InstallDriver;
  if Result <> '' then exit;

  HadService := ServiceState('{#Service}') <> 0;
  ServiceWasRunning := ServiceState('{#Service}') = StateRunning;
  OldPath := ImagePath('{#Service}');
  OldStart := StartType('{#Service}');
  HadPrototype := ServiceState('{#Prototype}') <> 0;
  PrototypeWasRunning := ServiceState('{#Prototype}') = StateRunning;
  PrototypeStart := StartType('{#Prototype}');
  Prepared := True;

  KillApp;
  if not StopOne('{#Service}') then Result := 'The installed WinSenseController service would not stop. Restart the PC and try again.'
  else if not MoveAside then Result := 'The installed version is in use. Restart the PC and try again.'
  else if not StopOne('{#Prototype}') then Result := 'The earlier DualSense service would not stop. Restart the PC and try again.'
  else if HadPrototype then Configure('{#Prototype}', StartDisabled, ImagePath('{#Prototype}'), '');
  if Result <> '' then Restore;
end;

{ --- After copying files --- }

function Activate: Boolean;
var
  Path: String;
  Manager, Handle: Cardinal;
  Code: Integer;
begin
  Result := False;
  Failure := '';
  Path := ExpandConstant('{app}\bin\WinSense.Service.exe');
  if HadService then
  begin
    if not Configure('{#Service}', StartAutomatic, '"' + Path + '"', EarlyGroup) then Failure := 'The service could not be updated.';
  end else
  begin
    Manager := OpenSCManager(0, 0, $F003F);
    Handle := CreateServiceApi(Manager, '{#Service}', 'WinSenseController', AllAccess, $10, StartAutomatic, 1, '"' + Path + '"', EarlyGroup, 0, 0, 0, 0);
    if Handle = 0 then Failure := SysErrorMessage(DLLGetLastError) else CloseServiceHandle(Handle);
    CloseServiceHandle(Manager);
  end;
  if Failure <> '' then exit;
  Exec(ExpandConstant('{sys}\sc.exe'), 'description {#Service} "Makes PlayStation controllers act as Xbox 360 controllers from startup, before sign-in."', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\sc.exe'), 'failure {#Service} reset= 86400 actions= restart/2000/restart/5000/restart/30000', '', SW_HIDE, ewWaitUntilTerminated, Code);

  Allow(Path);
  if not StartOne('{#Service}') then
  begin
    if Failure = '' then Failure := 'The service did not start.';
    exit;
  end;
  Sleep(4000);
  Result := ServiceState('{#Service}') = StateRunning;
  if not Result then Failure := 'The service started but then stopped.';
end;

{ The trial version put its files directly in the program folder. Only its kinds of files are removed. }
procedure RemoveTrial;
begin
  if not FileExists(ExpandConstant('{app}\WinSense.Service.exe')) then exit;
  Disallow(ExpandConstant('{app}\WinSense.Service.exe'));
  DelTree(ExpandConstant('{app}\*.dll'), False, True, False);
  DelTree(ExpandConstant('{app}\WinSense.*'), False, True, False);
  DeleteFile(ExpandConstant('{app}\createdump.exe'));
end;

procedure RemoveOldVersions;
var
  Folder: String;
begin
  if MovedAside and not DelTree(ExpandConstant('{app}\bin.previous'), True, True, True) then Log('Part of the old copy is still there.');
  RemoveTrial;
  Folder := ExpandConstant('{commonpf64}\{#Prototype}');
  if HadPrototype then DeleteOne('{#Prototype}');
  if FileExists(Folder + '\{#Prototype}.exe') then
  begin
    Disallow(Folder + '\{#Prototype}.exe');
    DelTree(Folder, True, True, True);
  end;
end;

{ Version 0.2.0 had no app, so after going back to it the shortcut must open its status box instead. }
procedure PointToOldApp;
begin
  if FileExists(ExpandConstant('{app}\bin\WinSense.App.exe')) then exit;
  RegDeleteValue(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Run', 'WinSenseController');
  CreateShellLink(ExpandConstant('{autoprograms}\WinSenseController.lnk'), '', ExpandConstant('{app}\bin\WinSense.Service.exe'), '--control', '', '', 0, SW_SHOWNORMAL);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Reason, After: String;
begin
  if CurStep <> ssPostInstall then exit;
  WizardForm.StatusLabel.Caption := 'Starting the service...';
  if Activate then
  begin
    Committed := True;
    RemoveOldVersions;
    exit;
  end;

  Reason := Failure;
  if Reason = '' then Reason := 'Unknown reason.';
  Restore;
  Failure := Reason;
  Disallow(ExpandConstant('{app}\bin\WinSense.Service.exe'));
  After := 'Nothing else was changed.';
  if HadService or HadPrototype then After := 'The version you had before is back in place.';
  if MovedAside then
  begin
    Allow(ExpandConstant('{app}\bin\WinSense.Service.exe'));
    PointToOldApp;
    if OldVersion <> '' then
    begin
      RegWriteStringValue(HKLM64, UninstallKey, 'DisplayVersion', OldVersion);
      RegWriteStringValue(HKLM64, UninstallKey, 'DisplayName', 'WinSenseController');
    end;
  end;
  SuppressibleMsgBox('The new version did not work: ' + Reason + #13#10#13#10 + After, mbCriticalError, MB_OK, IDOK);
end;

function Succeeded: Boolean;
begin
  Result := Committed;
end;

function GetCustomSetupExitCode: Integer;
begin
  if Failure <> '' then Result := 20 else Result := 0;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = wpFinished) and not Committed then
  begin
    WizardForm.FinishedHeadingLabel.Caption := 'WinSenseController was not installed';
    WizardForm.FinishedLabel.Caption := Failure;
  end;
end;

procedure DeinitializeSetup;
var
  Code: Integer;
begin
  Restore; { cancelled or failed part way; does nothing otherwise }
  { A first install that failed leaves nothing behind. }
  if (Failure <> '') and not Committed and not MovedAside and (OldVersion = '') and FileExists(ExpandConstant('{app}\uninstall\unins000.exe')) then
    Exec(ExpandConstant('{app}\uninstall\unins000.exe'), '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /FAILEDINSTALL', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

{ --- Uninstall --- }

function FailedInstall: Boolean;
begin
  Result := Pos('/FAILEDINSTALL', Uppercase(GetCmdTail)) > 0;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Path: String;
begin
  Path := ExpandConstant('{app}\bin\WinSense.Service.exe');
  if (Step = usUninstall) and not FailedInstall then
  begin
    StopOne('{#Service}');
    DeleteOne('{#Service}');
    KillOurs;
    Disallow(Path);
    Sleep(1000);
  end;
  if (Step = usPostUninstall) and not FailedInstall then
  begin
    RegDeleteKeyIncludingSubkeys(HKLM64, 'SOFTWARE\WinSenseController');
    if SuppressibleMsgBox('Keep your settings and logs in case you install WinSenseController again?', mbConfirmation, MB_YESNO, IDYES) = IDNO then
      DelTree(ExpandConstant('{commonappdata}\WinSenseController'), True, True, True);
    SuppressibleMsgBox('WinSenseController is removed. The ViGEmBus driver is still installed because other programs may use it. You can remove it in Settings, Apps, Installed apps.', mbInformation, MB_OK, IDOK);
  end;
end;
