; Backstage Studio — coordinated Windows bootstrapper
;
; One user-facing setup that installs Backstage Studio (GPL-3.0-or-later, Velopack) and, only when
; the user ticks the optional task, Pocket Remix Studio from its own official release with a
; SHA-256 check. Pocket Remix Studio keeps its own licence and uninstaller.
;
; Build (CI): ISCC.exe installer\BackstageStudio.iss /DAppVersion=0.1.1
; The CI job places the Velopack setup at installer\payload\BackstageSetup.exe first.
; No file here installs anything silently that the user did not confirm.

#ifndef AppVersion
  #define AppVersion "0.1.1"
#endif

[Setup]
AppId={{6D3B0C2E-7C1A-4B62-9E9D-2A5B8C41F7D3}
AppName=Backstage Studio
AppVersion={#AppVersion}
AppVerName=Backstage Studio {#AppVersion}
AppPublisher=Backstage Studio contributors
AppPublisherURL=https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero
AppSupportURL=https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero
AppUpdatesURL=https://github.com/jkillagen42-cell/Project-Backstage-an-all-in-one-companion-for-Clone-Hero
DefaultDirName={localappdata}\Programs\Backstage Studio
DefaultGroupName=Backstage Studio
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
OutputDir=..\candidate
OutputBaseFilename=BackstageStudio-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
LicenseFile=licenses\NOTICES.txt
SetupLogging=yes
UninstallDisplayName=Backstage Studio setup
UninstallDisplayIcon={app}\payload\BackstageSetup.exe
CloseApplications=no
RestartApplications=no
AllowNoIcons=yes
MinVersion=10.0.19041
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "pocketremix"; Description: "Also install Pocket Remix Studio (separately licensed, UNLICENSED). Downloads its own official installer from its GitHub release and checks its SHA-256."; GroupDescription: "Optional second application:"; Flags: unchecked

[Files]
Source: "payload\BackstageSetup.exe"; DestDir: "{app}\payload"; Flags: ignoreversion
Source: "pocket-remix-manifest.json"; DestDir: "{app}\payload"; Flags: ignoreversion
Source: "tools\Install-BackstageStudio.ps1"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "tools\Uninstall-Backstage.ps1"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "licenses\NOTICES.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}\licenses"; DestName: "LICENSE-GPL-3.0.txt"; Flags: ignoreversion

[Run]
Filename: "{localappdata}\ProjectBackstage\current\Backstage.App.exe"; Description: "Launch Backstage Studio"; Flags: nowait postinstall skipifsilent; Check: BackstageIsInstalled

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\Uninstall-Backstage.ps1"" -LogPath ""{localappdata}\Backstage\logs\uninstall.log"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveBackstage"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\payload"
Type: filesandordirs; Name: "{app}\tools"
Type: filesandordirs; Name: "{app}\licenses"

[Code]
var
  InstallExitCode: Integer;

function BackstageIsInstalled(): Boolean;
begin
  Result := FileExists(ExpandConstant('{localappdata}\ProjectBackstage\current\Backstage.App.exe'));
end;

function InstallerLogPath(): String;
begin
  Result := ExpandConstant('{localappdata}\Backstage\logs\installer.log');
end;

function RunCoordinatedInstall(): Integer;
var
  ResultCode: Integer;
  Parameters: String;
begin
  Parameters := '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\tools\Install-BackstageStudio.ps1') + '"'
    + ' -PayloadDir "' + ExpandConstant('{app}\payload') + '"'
    + ' -ManifestPath "' + ExpandConstant('{app}\payload\pocket-remix-manifest.json') + '"'
    + ' -LogPath "' + InstallerLogPath() + '"';
  if WizardIsTaskSelected('pocketremix') then
    Parameters := Parameters + ' -PocketRemix';

  if not Exec('powershell.exe', Parameters, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    ResultCode := -1;
  Result := ResultCode;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    InstallExitCode := RunCoordinatedInstall();
    if InstallExitCode = 3 then
    begin
      SuppressibleMsgBox('Backstage Studio was installed. Pocket Remix Studio was not installed because no'
        + ' verifiable official package was available for it. The installer log names the reason:'
        + #13#10 + InstallerLogPath(),
        mbInformation, MB_OK, MB_OK);
    end
    else if InstallExitCode <> 0 then
    begin
      SuppressibleMsgBox('Backstage Studio could not be installed completely.' + #13#10#13#10
        + 'The installer rolled back what it had started, so nothing is left half-installed.'
        + ' %LOCALAPPDATA%\Backstage user data was preserved.' + #13#10#13#10
        + 'Details are in this log file:' + #13#10 + InstallerLogPath(),
        mbError, MB_OK, MB_OK);
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    SuppressibleMsgBox('Backstage Studio has been removed.' + #13#10#13#10
      + 'Your Performance Sessions, controller and MIDI profiles, settings and library database'
      + ' were kept in %LOCALAPPDATA%\Backstage.' + #13#10#13#10
      + 'Pocket Remix Studio, if it was installed, is a separate product with its own uninstaller'
      + ' in Apps & features.',
      mbInformation, MB_OK, MB_OK);
  end;
end;
