[Setup]
AppId={{352DB55D-E6B4-4493-9FF6-203639F6E6D2}
AppName=IronLock
AppVersion=1.5.0
AppPublisher=IronLock
DefaultDirName={code:InstallRoot}
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=no
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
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
CloseApplicationsFilter=IronLock.App.exe,IronLock.Service.exe
RestartApplications=no
InfoBeforeFile=BeforeInstall.txt
InfoAfterFile=AfterInstall.txt
DisableWelcomePage=no

[Tasks]
Name: "tray"; Description: "Start the IronLock tray when I sign in"; GroupDescription: "Foreground usage, reminders and tab checks"
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts"

[Files]
Source: "..\artifacts\publish\IronLock.Service.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: ServiceNeedsUpdate
Source: "..\artifacts\publish\IronLock.App.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: DesktopNeedsUpdate

[Icons]
Name: "{autoprograms}\IronLock"; Filename: "{app}\IronLock.App.exe"
Name: "{autodesktop}\IronLock"; Filename: "{app}\IronLock.App.exe"; Tasks: desktopicon
Name: "{userstartup}\IronLock"; Filename: "{app}\IronLock.App.exe"; Parameters: "--tray"; Tasks: tray

[Run]
Filename: "{app}\IronLock.App.exe"; Description: "Open IronLock"; Flags: postinstall nowait skipifsilent runasoriginaluser

[Code]
const
  ServiceName = 'IronLockService';
var
  KeepService: Boolean;
  FullMode: Boolean;
  ModePage: TInputOptionWizardPage;

function InstallRoot(Param: String): String;
begin
  if FullMode then
    Result := ExpandConstant('{pf}\IronLock')
  else
    Result := ExpandConstant('{localappdata}\Programs\IronLock');
end;

function InstallModeName: String;
begin
  if FullMode then Result := 'machine' else Result := 'user';
end;

procedure WriteMode;
begin
  SaveStringToFile(ExpandConstant('{app}\mode.txt'), InstallModeName, False);
end;

function InitializeSetup: Boolean;
var
  Mode: String;
begin
  Mode := ExpandConstant('{param:MODE|}');
  FullMode := (Mode = 'full') or ((Mode = '') and IsAdmin);
  if Mode = 'user' then FullMode := False;
  Result := True;
end;

procedure InitializeWizard;
begin
  ModePage := CreateInputOptionPage(wpWelcome,
    'Install type',
    'Choose how IronLock should run on this PC.',
    'Full protection needs administrator approval. This account only does not.',
    True, False);
  ModePage.Add('Full protection (administrator). Blocks apps and websites even after the window is closed.');
  ModePage.Add('This account only (no administrator). Blocks apps and closes blocked tabs while IronLock is running.');
  ModePage.SelectedValueIndex := 0;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = ModePage.ID) and (ExpandConstant('{param:MODE|}') <> '');
end;

function ShellExecute(hwnd: HWND; lpOperation, lpFile, lpParameters, lpDirectory: String; nShowCmd: Integer): Integer;
  external 'ShellExecuteW@shell32.dll stdcall';

function NextButtonClick(CurPageID: Integer): Boolean;
var
  ResultCode: Integer;
  Params: String;
begin
  Result := True;
  if CurPageID <> ModePage.ID then Exit;
  FullMode := ModePage.SelectedValueIndex = 0;
  if FullMode and not IsAdmin then
  begin
    Params := '/MODE=full /ALLUSERS';
    if ExpandConstant('{param:TASKS|}') <> '' then
      Params := Params + ' /TASKS="' + ExpandConstant('{param:TASKS}') + '"';
    { Inno Setup blocks ShellExec from launching Setup itself, so no UAC prompt appears. }
    ResultCode := ShellExecute(WizardForm.Handle, 'runas', ExpandConstant('{srcexe}'), Params, '', SW_SHOW);
    if ResultCode > 32 then
      WizardForm.Close
    else
      MsgBox('Windows did not approve administrator rights for full protection. Choose This account only, or try Full protection again and approve the prompt.', mbError, MB_OK);
    Result := False;
  end;
end;

function ServiceNeedsUpdate(): Boolean;
var
  ServicePath: String;
begin
  if not FullMode then
  begin
    ServicePath := ExpandConstant('{app}\IronLock.Service.exe');
    Result := True;
    if FileExists(ServicePath) then
      Result := CompareText(GetSHA256OfFile(ServicePath), '{#GetSHA256OfFile(SourcePath + "..\artifacts\publish\IronLock.Service.exe")}') <> 0;
    Exit;
  end;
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
  if not FullMode then
  begin
    if FileExists(ExpandConstant('{app}\IronLock.Service.exe')) then
      Worker('--user-stop');
    Exit;
  end;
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
  Ret: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    WriteMode;
    if not FullMode then
    begin
      if not Exec(ExpandConstant('{app}\IronLock.Service.exe'), '--user', ExpandConstant('{app}'), SW_HIDE, ewNoWait, Ret) then
        RaiseException('Unable to start this-account protection.');
      Check(Worker('--user-ready'), 'Checking this-account protection');
      Exit;
    end;
    if KeepService then Exit;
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
var
  Mode: AnsiString;
begin
  Result := True;
  FullMode := True;
  if LoadStringFromFile(ExpandConstant('{app}\mode.txt'), Mode) and (Trim(Mode) = 'user') then
    FullMode := False;
  if FullMode and (Worker('--frozen') = 20) then
    Result := SuppressibleMsgBox('A Frozen lock is active. Uninstalling ends all locks and removes schedules and daily limits. Continue?',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var Ret: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    if not FullMode then
    begin
      Worker('--user-stop');
      Exit;
    end;
    if Sc('query ' + ServiceName) = 0 then Check(Worker('--stop'), 'Stopping IronLockService');
    Check(Worker('--cleanup'), 'Restoring browser policies and the hosts file');
    Ret := Sc('delete ' + ServiceName);
    if Ret <> 1060 then Check(Ret, 'Removing IronLockService');
  end;
end;
