[Setup]
AppId={{352DB55D-E6B4-4493-9FF6-203639F6E6D2}
AppName=IronLock
AppVersion=1.4.0
AppPublisher=IronLock
DefaultDirName={autopf}\IronLock
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\artifacts
OutputBaseFilename=IronLock-Setup-x64
SetupIconFile=..\src\IronLock.App\Assets\ironlock.ico
UninstallDisplayIcon={app}\IronLock.App.exe
WizardStyle=modern
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=yes
CloseApplicationsFilter=IronLock.App.exe
RestartApplications=no
InfoBeforeFile=BeforeInstall.txt

[Tasks]
Name: "tray"; Description: "Start the IronLock tray when I sign in"; GroupDescription: "Foreground usage and tab checks"

[Files]
Source: "..\artifacts\publish\IronLock.Service.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: ServiceNeedsUpdate
Source: "..\artifacts\publish\IronLock.App.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: DesktopNeedsUpdate

[Icons]
Name: "{autoprograms}\IronLock"; Filename: "{app}\IronLock.App.exe"
Name: "{userstartup}\IronLock"; Filename: "{app}\IronLock.App.exe"; Parameters: "--tray"; Tasks: tray

[Run]
Filename: "{app}\IronLock.App.exe"; Description: "Open IronLock"; Flags: postinstall nowait skipifsilent runasoriginaluser

[Code]
const
  ServiceName = 'IronLockService';
var
  KeepService: Boolean;

function ServiceNeedsUpdate(): Boolean;
begin
  Result := not KeepService;
end;

function DesktopNeedsUpdate(): Boolean;
var
  AppPath: String;
begin
  AppPath := ExpandConstant('{app}\IronLock.App.exe');
  Result := True;
  if FileExists(AppPath) then
    Result := CompareText(GetSHA256OfFile(AppPath), '{#GetSHA256OfFile(SourcePath + "..\artifacts\publish\IronLock.App.exe")}') <> 0;
end;

function Invoke(FileName, Parameters: String): Integer;
var Ret: Integer;
begin
  if not Exec(ExpandConstant(FileName), Parameters, ExpandConstant('{sys}'), SW_HIDE, ewWaitUntilTerminated, Ret) then
    RaiseException('Unable to run ' + FileName + '. ' + SysErrorMessage(Ret));
  Log(FileName + ' ' + Parameters + ' returned ' + IntToStr(Ret));
  Result := Ret;
end;

procedure Check(Ret: Integer; Action: String);
begin
  if Ret <> 0 then RaiseException(Action + ' failed with code ' + IntToStr(Ret) + '.');
end;

function Sc(Parameters: String): Integer;
begin
  Result := Invoke('{sys}\sc.exe', Parameters);
end;

function Worker(Parameters: String): Integer;
begin
  Result := Invoke('{app}\IronLock.Service.exe', Parameters);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Existing: Boolean;
  ServicePath: String;
begin
  Result := '';
  KeepService := False;
  Existing := Sc('query ' + ServiceName) = 0;
  ServicePath := ExpandConstant('{app}\IronLock.Service.exe');
  if Existing and FileExists(ServicePath) then
    if CompareText(GetSHA256OfFile(ServicePath), '{#GetSHA256OfFile(SourcePath + "..\artifacts\publish\IronLock.Service.exe")}') = 0 then
      KeepService := Worker('--wait-ready') = 0;
  if KeepService then
  begin
    Log('Keeping the identical, running IronLockService. Updating the desktop only.');
    Exit;
  end;
  if ExpandConstant('{param:DesktopOnly|0}') = '1' then
  begin
    Result := 'Desktop-only update requires the matching IronLock service to be installed and running.';
    Exit;
  end;
  if Existing then
  begin
    if not FileExists(ServicePath) then
      Result := 'A service already uses the IronLock name. Resolve that conflict first.'
    else if Worker('--stop') <> 0 then
      Result := 'Could not stop the existing IronLock service. Close the tray and retry.';
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Options: String;
begin
  if (CurStep = ssPostInstall) and not KeepService then
  begin
    Check(Worker('--provision'), 'Securing the state directory and identifying the signed-in user');
    Options := ' binPath= "\"' + ExpandConstant('{app}\IronLock.Service.exe') +
               '\"" start= auto obj= LocalSystem DisplayName= "IronLock Focus Enforcement Service"';
    if Sc('query ' + ServiceName) = 0 then
      Check(Sc('config ' + ServiceName + Options), 'Updating IronLockService')
    else
      Check(Sc('create ' + ServiceName + Options), 'Registering IronLockService');
    Check(Sc('failure ' + ServiceName + ' reset= 0 actions= restart/1000/restart/2000/restart/5000'), 'Configuring recovery');
    Check(Sc('start ' + ServiceName), 'Starting IronLockService');
    Check(Worker('--wait-ready'), 'Checking service startup');
  end;
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  if Worker('--frozen') = 20 then
    Result := SuppressibleMsgBox('A Frozen lock is active. Uninstalling ends all locks and removes schedules and daily limits. Continue?',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var Ret: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    if Sc('query ' + ServiceName) = 0 then Check(Worker('--stop'), 'Stopping IronLockService');
    Check(Worker('--cleanup'), 'Restoring browser policies and the hosts file');
    Ret := Sc('delete ' + ServiceName);
    if Ret <> 1060 then Check(Ret, 'Removing IronLockService');
  end;
end;
