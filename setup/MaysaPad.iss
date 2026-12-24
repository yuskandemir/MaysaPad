; Build with Build-Setup.ps1 using Inno Setup 7 (x64).
; TestBuild redirects the install, icons and uninstaller to an isolated folder.
; It never starts the driver, creates a Windows uninstall entry or runs MaysaPad.
#define Product 'MaysaPad'
#define Release '1.0.0'
#define Root '..'
#define AppSource Root + '\dist\MaysaPad-' + Release
#define CableHash 'BC44E8974191A5A2427D6C979E2DAB08DBB09925F3F435DFA2F0BA3E45B6EB90'
#define ExeHash '734C35DFA6D98F48782A451633CEB471166EC70D60482FD89A1123D0EE3C4F41'

[Setup]
#ifdef TestBuild
AppId={{F695BF50-C6A3-4673-8794-0627B6910D61}
DefaultDirName={src}\Test\MaysaPad
CreateUninstallRegKey=no
UsePreviousAppDir=no
UsePreviousGroup=no
OutputDir={#Root}\.tooling\setup
OutputBaseFilename=MaysaPad-Setup-Test
#else
AppId={{E2C01884-13D2-47BB-87E8-A9B6B71F8025}
DefaultDirName={localappdata}\Programs\MaysaPad
OutputDir={#Root}\dist
OutputBaseFilename=MaysaPad-Setup-{#Release}-win-x64
#endif
AppName={#Product}
AppVersion={#Release}
AppVerName=MaysaPad {#Release}
AppPublisher=MaysaPad
AppPublisherURL=https://github.com/yuskandemir/MaysaPad
AppSupportURL=https://github.com/yuskandemir/MaysaPad/issues
AppUpdatesURL=https://github.com/yuskandemir/MaysaPad/releases/latest
VersionInfoVersion={#Release}.0
#ifdef TestBuild
VersionInfoDescription=MaysaPad QA
#else
VersionInfoDescription=MaysaPad Setup
#endif
VersionInfoProductName=MaysaPad
VersionInfoProductVersion={#Release}.0
UninstallDisplayName=MaysaPad
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible and not arm64
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
PrivilegesRequired=lowest
DefaultGroupName=MaysaPad
UninstallDisplayIcon={app}\MaysaPad.exe
SetupIconFile=..\src\Assets\MaysaPad.ico
WizardStyle=modern dark
WizardImageFile={#Root}\.tooling\setup\Panel.png
WizardSmallImageFile={#Root}\.tooling\setup\Header.png
WizardSizePercent=110
DisableWelcomePage=yes
DisableDirPage=no
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableFinishedPage=no
UsePreviousTasks=no
AllowNoIcons=no
ArchiveExtraction=full
Compression=zip/1
SolidCompression=no
#ifdef TestBuild
SetupMutex=Local\MaysaPad_QA_Setup_01
#else
SetupMutex=Local\MaysaPad_Setup_01
AppMutex=Local\MaysaPad_App_01
#endif
CloseApplications=no
RestartApplications=no
AlwaysRestart=no
RestartIfNeededByRun=no
Uninstallable=yes
ChangesAssociations=no
ChangesEnvironment=no
SetupLogging=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
SetupWindowTitle=%1 Setup
SetupAppRunningError=MaysaPad is running. Right-click its icon in the system tray, select “Quit MaysaPad” and click OK to continue.
UninstallAppRunningError=Right-click MaysaPad in the system tray and select “Quit MaysaPad”. Click OK to continue uninstalling.
#ifdef TestBuild
WizardSelectDir=Installation folder · Local test
#else
WizardSelectDir=Installation folder
#endif
SelectDirDesc=Install MaysaPad for this Windows account.
SelectDirLabel3=App folder
SelectDirBrowseLabel=Your clips and settings are stored separately. Updating MaysaPad keeps them in place.
ExitSetupTitle=Exit setup
ExitSetupMessage=Setup is still in progress. Do you want to exit?
WizardSelectTasks=Audio and shortcuts
SelectTasksDesc=Choose what to install with MaysaPad.
SelectTasksLabel2=You can always open MaysaPad from the Start menu.
WizardInstalling=Installing MaysaPad
FinishedHeadingLabel=MaysaPad is ready
FinishedLabel=Open MaysaPad from the Start menu.
FinishedLabelNoIcons=Open MaysaPad from its installation folder.
ConfirmUninstall=Uninstall MaysaPad for this account?%n%nYour clips and settings will stay on this PC. Other apps may use VB-CABLE, so you can uninstall it separately.
UninstalledAll=MaysaPad has been removed. Your clips and settings are still on this PC.
ButtonNext=&Next
ButtonBack=&Back
ButtonInstall=&Install
ButtonFinish=&Finish

[Tasks]
Name: "cable"; Description: "Install the VB-CABLE driver"; GroupDescription: "Send audio to games and recording apps"; Check: OfferCable
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts"

[Files]
; Preserve identical installer bytes after a fresh checkout or ZIP extraction.
Source: "{#AppSource}\MaysaPad.exe"; DestDir: "{app}"; Flags: ignoreversion notimestamp
Source: "{#AppSource}\UserGuide.txt"; DestDir: "{app}"; Flags: ignoreversion notimestamp
Source: "{#AppSource}\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion notimestamp
Source: "VB-CABLE.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion notimestamp
Source: "{#Root}\dist\Driver\VBCABLE_Driver_Pack46.zip"; Flags: dontcopy notimestamp
#ifdef TestBuild
Source: "{#Root}\.tooling\setup\CableProbe.exe"; Flags: dontcopy notimestamp
#endif

[Icons]
#ifdef TestBuild
Name: "{app}\Test Start Menu\MaysaPad"; Filename: "{app}\MaysaPad.exe"; WorkingDir: "{app}"
Name: "{app}\Test Desktop\MaysaPad"; Filename: "{app}\MaysaPad.exe"; WorkingDir: "{app}"; Tasks: desktopicon
#else
Name: "{userprograms}\MaysaPad"; Filename: "{app}\MaysaPad.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\MaysaPad"; Filename: "{app}\MaysaPad.exe"; WorkingDir: "{app}"; Tasks: desktopicon
#endif

#ifndef TestBuild
[Run]
Filename: "{app}\MaysaPad.exe"; WorkingDir: "{app}"; Description: "Open MaysaPad"; Flags: runasoriginaluser postinstall nowait skipifsilent; Check: CanRunApp
Filename: "{app}\UserGuide.txt"; WorkingDir: "{app}"; Description: "Read the user guide"; Flags: shellexec runasoriginaluser postinstall unchecked nowait skipifsilent; Check: CanRunApp
#endif

[Code]
const
  ServiceKey = 'SYSTEM\CurrentControlSet\Services\VBAudioVACMME';
  PackageName = 'VBCABLE_Driver_Pack46.zip';
  CableArguments = '-i -h';
  SupportPage = 'https://vb-audio.com/Services/licensing.htm';
  CableNew = 0;
  CableInstalled = 1;
  CableRemoving = 2;
  CableRemnants = 3;
var
  CableNote: TNewStaticText;
  Support: TNewLinkLabel;
  FinishNote, FinishTitle: String;
  RestartPending, DriverConfirmed, NoticeShown, CountdownStarted, AudioReady: Boolean;

function RestartBlockedByArgument: Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if (CompareText(ParamStr(I), '/NORESTART') = 0) or
       (CompareText(ParamStr(I), '/SILENT') = 0) or
       (CompareText(ParamStr(I), '/VERYSILENT') = 0) then Result := True;
end;

function RestartAllowed: Boolean;
begin
#ifdef TestBuild
  { The actual QA process is always silent and /NORESTART. Only the test
    input simulates a user's choices. No system call is compiled into QA. }
  Result := (ExpandConstant('{param:TESTSILENT|0}') <> '1') and
    (ExpandConstant('{param:TESTNORESTART|0}') = '0');
#else
  Result := not WizardSilent and not RestartBlockedByArgument();
#endif
end;

function CableState: Integer;
var
  Pending: Cardinal;
begin
#ifdef TestBuild
  Result := StrToIntDef(ExpandConstant('{param:TESTCABLE|0}'), 0);
#else
  Result := CableNew;
  if RegKeyExists(HKLM64, ServiceKey) then begin
    Result := CableInstalled;
    if RegQueryDWordValue(HKLM64, ServiceKey, 'DeleteFlag', Pending) and (Pending <> 0) then
      Result := CableRemoving;
  end else if FileExists(ExpandConstant('{pf64}\VB\CABLE\VBCABLE_Setup_x64.exe')) then
    Result := CableRemnants;
#endif
end;

function CableCanInstall: Boolean;
var
  State: Integer;
begin
  State := CableState();
  Result := (State = CableNew) or (State = CableRemnants);
end;

function OfferCable: Boolean;
begin
  Result := CableState() <> CableInstalled;
#ifndef TestBuild
  Result := Result and not WizardSilent;
#endif
end;

function CanRunApp: Boolean;
begin
  Result := not RestartPending and (CableState() <> CableRemoving);
end;

procedure OpenSupport(Sender: TObject; const Link: String; LinkType: TSysLinkType);
var
  Code: Integer;
  Page: String;
begin
  if LinkType <> sltID then exit;
  if Link = 'cable' then Page := 'https://vb-audio.com/Cable/'
  else if Link = 'support' then Page := SupportPage
  else exit;
  if not ShellExecAsOriginalUser('open', Page, '', '', SW_SHOWNORMAL, ewNoWait, Code) then
    MsgBox(Page, mbInformation, MB_OK);
end;

procedure InitializeWizard;
var
  Area: Integer;
begin
  with WizardForm do begin
    Area := ScaleY(126);
    TasksList.Height := TasksList.Height - Area;
    CableNote := TNewStaticText.Create(WizardForm);
    CableNote.Parent := SelectTasksPage;
    CableNote.AutoSize := False;
    CableNote.WordWrap := True;
    CableNote.Left := TasksList.Left;
    CableNote.Top := TasksList.Top + TasksList.Height + ScaleY(9);
    CableNote.Width := TasksList.Width;
    CableNote.Height := ScaleY(90);
    Support := TNewLinkLabel.Create(WizardForm);
    Support.AutoSize := False;
    Support.Width := TasksList.Width;
    Support.Left := TasksList.Left;
    Support.Top := CableNote.Top + ScaleY(93);
    Support.Caption := '<a id="cable">www.vb-cable.com</a>   ·   <a id="support">Licensing and donations</a>';
    Support.UseVisualStyle := HighContrastActive;
    Support.OnLinkClick := @OpenSupport;
    Support.Parent := SelectTasksPage;
    Support.AdjustHeight();
  end;
end;

procedure ExplainCable;
var
  RestartMessage: String;
begin
  NoticeShown := CableCanInstall() and RestartAllowed();
  if NoticeShown then
    RestartMessage := 'Save your work. Windows will restart 10 seconds after the driver is installed. Press any key during the countdown to cancel.'
  else
    RestartMessage := 'Restart Windows manually after installing the driver.';
  case CableState() of
    CableInstalled:
      CableNote.Caption := 'VB-CABLE is already installed. Setup will leave it in place.' + #13#10 +
        'MaysaPad selects your audio devices automatically.' + #13#10 +
        'VB-CABLE is donationware from VB-Audio.';
    CableRemnants:
      CableNote.Caption := 'Setup found an earlier copy of VB-CABLE. Reinstalling this donationware driver requires administrator permission.' + #13#10 + RestartMessage;
    CableRemoving:
      CableNote.Caption := 'Restart Windows to finish removing the previous driver, then run setup again. To install only MaysaPad now, clear the driver checkbox.' + #13#10 +
        'VB-CABLE is donationware from VB-Audio.';
  else
    CableNote.Caption := 'VB-CABLE carries your voice and clips. This donationware driver from VB-Audio requires administrator permission.' + #13#10 + RestartMessage;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpSelectTasks) and WizardIsTaskSelected('cable') and
     (CableState() = CableRemoving) and not WizardSilent then begin
    MsgBox('Restart Windows to finish removing the previous VB-CABLE driver. Then run setup again.' + #13#10#13#10 +
      'To install just MaysaPad now, clear the driver checkbox.', mbInformation, MB_OK);
    Result := False;
  end;
end;

function LaunchCable(const Folder: String; var Code: Integer): Boolean;
var
  Executable, Verb: String;
begin
  { Only an explicit selection in the interactive MaysaPad wizard can get
    here in the release build. Windows retains its own elevation prompt. }
#ifdef TestBuild
  ExtractTemporaryFile('CableProbe.exe');
  Executable := ExpandConstant('{tmp}\CableProbe.exe');
  Verb := 'open';
  { Headless build environments may have no Windows shell broker. }
  if ExpandConstant('{param:TESTSHELL|0}') <> '1' then begin
    Result := Exec(Executable, CableArguments, Folder, SW_HIDE, ewWaitUntilTerminated, Code);
    exit;
  end;
  Log('TEST_NATIVE_SHELL');
#else
  Executable := Folder + '\VBCABLE_Setup_x64.exe';
  Verb := 'runas';
#endif
  Result := ShellExec(Verb, Executable, CableArguments, Folder, SW_HIDE, ewWaitUntilTerminated, Code);
end;

procedure ReportCable(Started: Boolean; Code, State: Integer);
var
  Outcome: String;
begin
  RestartPending := False;
  DriverConfirmed := False;
  FinishTitle := 'MaysaPad is installed';
  if not Started then begin
    if Code = 1223 then begin
      Outcome := 'cancelled';
      FinishNote := 'VB-CABLE needs administrator permission. The driver was skipped.';
    end else begin
      Outcome := 'launch-error';
      FinishNote := 'Windows could not start the driver installer (code ' + IntToStr(Code) + ').';
    end;
    FinishNote := FinishNote + #13#10#13#10 +
      'You can preview clips. To send them, run setup again and select the VB-CABLE driver.';
  end else if ((Code = 0) or (Code = 3010)) and (State = CableInstalled) then begin
    Outcome := 'installed';
    RestartPending := True;
    DriverConfirmed := True;
    FinishTitle := 'Setup complete';
    FinishNote := 'VB-CABLE is installed. Restart Windows and open MaysaPad. The app will select your audio devices automatically.';
  end else if (State = CableInstalled) or (State = CableRemoving) or (Code = 3010) then begin
    Outcome := 'restart-check';
    RestartPending := True;
    FinishNote := 'The driver state changed. Restart Windows and check for CABLE Input and CABLE Output. Keep your headphones or speakers selected for playback.';
  end else begin
    Outcome := 'not-confirmed';
    FinishNote := 'Setup could not verify the VB-CABLE installation';
    if Code <> 0 then FinishNote := FinishNote + ' (code ' + IntToStr(Code) + ')';
    FinishNote := FinishNote + '. You can preview clips. To send them, restart Windows and run setup again to install VB-CABLE.';
  end;
  Log('VB-CABLE result=' + Outcome + ' code=' + IntToStr(Code) + ' state=' + IntToStr(State));
end;

function RunSetupHelper(const Argument: String; var Code: Integer): Boolean;
var
  AppPath: String;
begin
  Result := False;
  Code := -1;
#ifdef TestBuild
  Log('TEST_SETUP_HELPER=' + Argument);
  Code := 0;
  Result := True;
  if Argument = '--setup-countdown' then begin
    Code := StrToIntDef(ExpandConstant('{param:TESTEXIT|73}'), -1);
    Result := Code <> -1;
  end else if Argument = '--prepare-audio' then begin
    Code := StrToIntDef(ExpandConstant('{param:TESTPREPARE|0}'), -1);
    Result := Code <> -1;
  end else if Argument = '--finish-audio' then begin
    Code := StrToIntDef(ExpandConstant('{param:TESTFINISH|0}'), -1);
    Result := Code <> -1;
  end;
#else
  AppPath := ExpandConstant('{app}\MaysaPad.exe');
  if CompareText(GetSHA256OfFile(AppPath), '{#GetSHA256OfFile(AppSource + "\MaysaPad.exe")}') <> 0 then exit;
  Result := ExecAsOriginalUser(AppPath, Argument, ExpandConstant('{app}'),
                              SW_SHOWNORMAL, ewWaitUntilTerminated, Code);
#endif
end;

function AudioSetup(const Argument: String): Boolean;
var
  Code: Integer;
begin
  Result := False;
  try
    Result := RunSetupHelper(Argument, Code) and (Code = 0);
    if not Result then
      Log('Audio preferences unavailable ' + Argument + ' code=' + IntToStr(Code));
  except
    Log('Audio preferences unavailable ' + Argument);
  end;
end;

function ShouldCountDown: Boolean;
begin
  Result := DriverConfirmed and RestartPending and AudioReady and NoticeShown and RestartAllowed() and
    not CountdownStarted;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = wpFinished) and ShouldCountDown();
end;

function StillInstalled: Boolean;
begin
#ifdef TestBuild
  Result := ExpandConstant('{param:TESTLOST|0}') <> '1';
#else
  Result := CableState() = CableInstalled;
#endif
end;

procedure FinishDriverInstall;
var
  Code: Integer;
  OK: Boolean;
begin
  if not ShouldCountDown() then exit;
  CountdownStarted := True;
  try
    OK := RunSetupHelper('--setup-countdown', Code);
    if OK and (Code = 0) then begin
      Log('VB-CABLE countdown cancelled');
      exit;
    end;
    if OK and (Code = 73) and RestartAllowed() and StillInstalled() then begin
#ifdef TestBuild
      Log('TEST_RESTART_REQUEST');
      exit;
#else
      { Windows treats a positive timeout as force-close. The cancellable
        interval has already elapsed. Never force an application to quit. }
      if Exec(ExpandConstant('{sys}\shutdown.exe'), '/r /t 0 /d p:2:4', '',
              SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0) then exit;
#endif
    end;
  except
    Log('VB-CABLE countdown not completed');
  end;
#ifdef TestBuild
  Log('TEST_RESTART_DEFERRED');
#else
  MsgBox('MaysaPad is installed. Windows could not restart automatically. Save your work and restart Windows.', mbInformation, MB_OK);
#endif
end;

procedure InstallCable;
var
  Archive, Folder, Vendor: String;
  Code, State: Integer;
  Started, Prepared: Boolean;
#ifdef TestBuild
  Scenario: String;
#endif
begin
#ifndef TestBuild
  if WizardSilent then exit;
#else
  Log('TEST_CABLE_STATE=' + IntToStr(CableState()));
  if RestartBlockedByArgument() then Log('TEST_INTERACTIVE_GUARD');
  NoticeShown := ExpandConstant('{param:TESTNOTICE|1}') = '1';
  if WizardIsTaskSelected('cable') then Log('TEST_CABLE_SELECTED');
  if ExpandConstant('{param:TESTSILENT|0}') = '1' then exit;
#endif
  if not WizardIsTaskSelected('cable') or not CableCanInstall() then exit;
  WizardForm.StatusLabel.Caption := 'Verifying the VB-CABLE package…';
  WizardForm.FilenameLabel.Caption := '';
  WizardForm.ProgressGauge.Style := npbstMarquee;
  try
    try
      ExtractTemporaryFile(PackageName);
      Archive := ExpandConstant('{tmp}\') + PackageName;
      if CompareText(GetSHA256OfFile(Archive), '{#CableHash}') <> 0 then RaiseException('The package could not be verified.');
      Folder := ExpandConstant('{tmp}\VB-CABLE');
      if not ForceDirectories(Folder) then RaiseException('Unable to create a temporary folder.');
      ExtractArchive(Archive, Folder, '', True, nil);
      Vendor := Folder + '\VBCABLE_Setup_x64.exe';
      if CompareText(GetSHA256OfFile(Vendor), '{#ExeHash}') <> 0 then RaiseException('The vendor installer could not be verified.');
      if not FileExists(Folder + '\vbMmeCable64_win10.inf') or not FileExists(Folder + '\vbaudio_cable64_win10.cat') then
        RaiseException('The driver package is incomplete.');
      if not CableCanInstall() then exit;
#ifdef TestBuild
      Log('TEST_VERIFIED_VENDOR_ARCHIVE');
#endif
      WizardForm.StatusLabel.Caption := 'Checking your audio devices…';
      Prepared := AudioSetup('--prepare-audio');
      WizardForm.StatusLabel.Caption := 'Installing the VB-CABLE driver…';
      WizardForm.FilenameLabel.Caption := 'Windows may ask for administrator permission. Wait for setup to finish.';
      Code := -1;
      Started := LaunchCable(Folder, Code);
#ifdef TestBuild
      { The probe only checks argv, launch mode and working directory.
        Exercise the same result handling without modifying a system driver. }
      if not Started or (Code <> 73) then
        RaiseException('QA probe failed (' + IntToStr(Code) + ').');
      Log('TEST_HIDDEN_INSTALL_CALL_OK');
      Scenario := ExpandConstant('{param:TESTRESULT|ok}');
      State := CableNew;
      Code := 0;
      if Scenario = 'ok' then State := CableInstalled
      else if Scenario = 'verified3010' then begin State := CableInstalled; Code := 3010; end
      else if Scenario = 'partial' then begin State := CableInstalled; Code := 7; end
      else if Scenario = 'removing' then State := CableRemoving
      else if Scenario = 'cancel' then begin Started := False; Code := 1223; end
      else if Scenario = 'launch' then begin Started := False; Code := 5; end
      else if Scenario = 'error' then Code := 7
      else if Scenario = 'restart' then Code := 3010
      else if Scenario = 'unverified' then State := CableRemnants;
#else
      State := CableState();
#endif
      ReportCable(Started, Code, State);
      WizardForm.StatusLabel.Caption := 'Restoring your audio preferences…';
      { A partial driver install can also change Windows defaults. Only
        restore a snapshot produced by this attempt. If the helper failed
        earlier, there could still be a previous attempt's backup on disk. }
      AudioReady := False;
      if Prepared then begin
        if RestartPending then AudioReady := AudioSetup('--finish-audio')
        else AudioSetup('--discard-setup-audio');
      end;
      if DriverConfirmed and not AudioReady then begin
        Log('VB-CABLE manual restart required after audio check');
        FinishNote := 'VB-CABLE is installed. Setup could not verify your previous audio settings. ' +
          'Save your work and restart Windows. Then check your microphone and speakers in Windows sound settings.';
      end;
#ifdef TestBuild
      if CanRunApp() then Log('TEST_APP_ALLOWED') else Log('TEST_APP_DEFERRED');
      FinishTitle := 'Local test';
      FinishNote := 'Command verified. The test did not install a driver.';
#endif
    except
      DriverConfirmed := False;
      FinishTitle := 'MaysaPad is installed';
      FinishNote := 'VB-CABLE setup could not finish. ' + GetExceptionMessage;
      Log(FinishNote);
    end;
  finally
    WizardForm.ProgressGauge.Style := npbstNormal;
    WizardForm.ProgressGauge.Position := WizardForm.ProgressGauge.Max;
    WizardForm.FilenameLabel.Caption := '';
  end;
end;

{ Retire only exact, unmodified copies distributed with 0.5.5. }
procedure RetireGuide(const RelativePath, KnownHash: String);
var
  Path: String;
begin
  Path := ExpandConstant('{app}\') + RelativePath;
  try
    if FileExists(Path) and (CompareText(GetSHA256OfFile(Path), KnownHash) = 0) then
      if not DeleteFile(Path) then Log('Could not retire ' + RelativePath);
  except
    Log('Kept existing file ' + RelativePath);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin
    RetireGuide('Kullanim.txt', 'B8739EDFAE4919139D07EFB256A64E23B24F503FE8800E2B5EF2280037BAA538');
    RetireGuide('licenses\Bagimliliklar.txt', 'AF5619E8FC4A68F39D2B246AD51C618FECE166ECA518D4E773DA7F2BA7D73960');
    InstallCable();
  end;
  if CurStep = ssDone then FinishDriverInstall();
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectDir then WizardForm.NextButton.Caption := '&Next';
  if CurPageID = wpSelectTasks then begin
    ExplainCable();
    WizardForm.NextButton.Caption := '&Install';
  end;
  if CurPageID = wpFinished then begin
    if FinishNote = '' then begin
      case CableState() of
        CableInstalled: FinishNote := 'MaysaPad selects your devices automatically. Click “Start mixing” and leave your game or recording app’s microphone on “Default”.';
        CableRemoving: FinishNote := 'Restart Windows to finish removing the previous driver. Then run setup again to add VB-CABLE.';
      else
        FinishNote := 'You can add and preview clips. To send them to games or recording apps, run setup again and select VB-CABLE.';
      end;
    end;
    with WizardForm do begin
      if FinishTitle <> '' then FinishedHeadingLabel.Caption := FinishTitle;
      FinishedLabel.Caption := FinishNote;
      FinishedLabel.AdjustHeight();
      RunList.Top := FinishedLabel.Top + FinishedLabel.Height + ScaleY(12);
      if RunList.Top < FinishedPage.ClientHeight then
        RunList.Height := FinishedPage.ClientHeight - RunList.Top;
    end;
  end;
end;
