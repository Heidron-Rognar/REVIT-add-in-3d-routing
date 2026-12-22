; SmoothRoute — one-click Setup.exe for other PCs (Revit 2026 add-in)
;
; End users only need Windows + Revit 2026. They do NOT need the .NET SDK,
; PowerShell, Git, or the source ZIP: this installer carries the prebuilt
; add-in DLL (framework-dependent, like Install-Revit.ps1 produces).
;
; Built by scripts\package-installer.ps1 on a Windows PC that has
; Revit 2026 + the .NET 8 SDK + Inno Setup (6 or newer). See docs/installer.md.
;
; Install is per-user (no admin prompt):
;   DLL      -> %LOCALAPPDATA%\SmoothRoute\2026
;   Manifest -> %APPDATA%\Autodesk\Revit\Addins\2026\SmoothRoute.addin
;               (written by write-manifest.ps1 via [Code]: the path
;               contains the user name, and the file must be UTF-8)

#define MyAppName "SmoothRoute"

#ifndef AppVersion
  #define AppVersion "2026"
#endif

#ifndef StagedDir
  #define StagedDir "staging"
#endif

[Setup]
AppId={{3F8A2C1D-7B4E-4A91-B2C6-5D9E0F1A2B3C}
AppName={#MyAppName}
AppVersion={#AppVersion}
AppPublisher=SmoothRoute
AppPublisherURL=https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing
AppSupportURL=https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/blob/main/docs/setup-on-a-new-pc.md
DefaultDirName={localappdata}\SmoothRoute\2026
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=Output
OutputBaseFilename=SmoothRoute-Setup-2026
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; Never force-close Revit: the user's unsaved work matters more than the
; install. InitializeSetup blocks with a clear message instead.
CloseApplications=no
SetupMutex=SmoothRouteSetup2026
UninstallDisplayName=SmoothRoute (Revit 2026 add-in)

[Files]
Source: "{#StagedDir}\SmoothRoute.Addin.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#StagedDir}\SmoothRoute.Addin.deps.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#StagedDir}\SmoothRoute.Addin.runtimeconfig.json"; DestDir: "{app}"; Flags: ignoreversion
; Optional bundled prerequisite: Microsoft's .NET 8 Desktop Runtime (x64)
; installer, staged by scripts\package-installer.ps1 (default) into the
; staging folder and only *run* by [Code] when detection fails — most PCs
; (Revit 2026 normally provides the runtime) never touch it. This is the
; small runtime, deliberately NOT the ~215 MB SDK: the SDK is build-time
; only, and this setup already carries the prebuilt DLL.
; Included only when the packager passes /DIncludeDotNetRuntime=1
; (it stages the file first and verifies the final exe size after).
; A previous #ifexist-guarded version silently compiled without the
; runtime (2.41 MB output), so inclusion is now explicit, not probed.
#ifdef IncludeDotNetRuntime
Source: "{#StagedDir}\dotnet-windowsdesktop-runtime-8.0-x64.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall
#endif
; Temporary helper: writes the .addin manifest as UTF-8 (see
; write-manifest.ps1). Deleted by [Code] right after it runs, and by
; deleteafterinstall as a backstop if setup is interrupted.
Source: "write-manifest.ps1"; DestDir: "{app}"; Flags: ignoreversion deleteafterinstall
; End-user updater ("Update SmoothRoute" in Start): checks the latest
; GitHub Release and silently runs its Setup.exe. Needs no SDK. Lives
; outside {app} so updating {app} never removes the updater itself.
Source: "update-smoothroute-exe.ps1"; DestDir: "{localappdata}\SmoothRoute\UpdaterExe"; Flags: ignoreversion
Source: "Update-SmoothRoute.cmd"; DestDir: "{localappdata}\SmoothRoute\UpdaterExe"; Flags: ignoreversion

[Icons]
; Replaces the old source-updater shortcut of the same name (that one
; needed the .NET SDK + a source build on the user's PC).
Name: "{userprograms}\SmoothRoute\Update SmoothRoute"; Filename: "{localappdata}\SmoothRoute\UpdaterExe\Update-SmoothRoute.cmd"; WorkingDir: "{localappdata}\SmoothRoute\UpdaterExe"; Comment: "Close Revit, then download and install the latest SmoothRoute release from GitHub."

[UninstallDelete]
; The manifest is written by [Code], so Inno would not remove it otherwise.
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2026\SmoothRoute.addin"
; Written by [Code] (updater version tracking), so Inno would not
; remove it otherwise.
Type: files; Name: "{localappdata}\SmoothRoute\UpdaterExe\version.txt"
; Leftover from the old source-updater install; harmless if absent.
Type: files; Name: "{userprograms}\SmoothRoute\Update SmoothRoute.lnk"

[Code]
var
  RevitDirPage: TInputDirWizardPage;
  RevitDir: String;

function WithSlash(const Dir: String): String;
begin
  Result := Dir;
  if (Length(Result) = 0) or (Result[Length(Result)] <> '\') then
    Result := Result + '\';
end;

function RevitFilesExist(const Dir: String): Boolean;
begin
  Result := FileExists(WithSlash(Dir) + 'RevitAPI.dll') and
            FileExists(WithSlash(Dir) + 'RevitAPIUI.dll');
end;

function IsRevitRunning: Boolean;
var
  Wnd: HWND;
begin
  Wnd := FindWindowByClassName('RevitFrame');
  Result := Wnd <> 0;
end;

function DotNet8DesktopFound: Boolean;
var
  FindRec: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf}\dotnet\shared\Microsoft.WindowsDesktop.App\8.*'), FindRec);
  if Result then
    FindClose(FindRec);
end;

function InitializeSetup: Boolean;
begin
  Result := True;
  if IsRevitRunning then
  begin
    MsgBox('Revit 2026 is still open.'#13#10#13#10 +
           'Close Revit completely (save your work first), then run SmoothRoute Setup again.',
           mbError, MB_OK);
    Result := False;
  end;
end;

function InitializeUninstall: Boolean;
begin
  Result := True;
  if IsRevitRunning then
  begin
    MsgBox('Revit 2026 is still open.'#13#10#13#10 +
           'Close Revit completely, then uninstall SmoothRoute again.',
           mbError, MB_OK);
    Result := False;
  end;
end;

procedure InitializeWizard;
begin
  if FileExists('D:\Games\revit\Revit 2026\RevitAPI.dll') then
    RevitDir := 'D:\Games\revit\Revit 2026'
  else
    RevitDir := ExpandConstant('{commonpf}\Autodesk\Revit 2026');

  RevitDirPage := CreateInputDirPage(wpSelectDir,
    'Autodesk Revit 2026 folder',
    'SmoothRoute works inside Revit 2026',
    'Choose the folder where Revit 2026 is installed (the folder containing RevitAPI.dll). '
    + 'Leave this as-is if you are not sure.',
    False, '');
  RevitDirPage.Add('Revit 2026 folder:');
  RevitDirPage.Values[0] := RevitDir;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if PageID = RevitDirPage.ID then
    Result := RevitFilesExist(RevitDirPage.Values[0]);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = RevitDirPage.ID then
  begin
    RevitDir := RevitDirPage.Values[0];
    if not RevitFilesExist(RevitDir) then
    begin
      MsgBox('RevitAPI.dll and RevitAPIUI.dll were not found in:'#13#10#13#10 +
             RevitDir + #13#10#13#10 +
             'Please install Autodesk Revit 2026, or choose the correct Revit 2026 folder.',
             mbError, MB_OK);
      Result := False;
    end;
  end;
end;

procedure BackupOne(const Src, Dest: String);
begin
  if FileExists(Src) then
    RenameFile(Src, Dest);
end;

procedure BackupPreviousInstall;
var
  AppDir, BackupDir: String;
begin
  AppDir := ExpandConstant('{localappdata}\SmoothRoute\2026');
  if not (FileExists(AppDir + '\SmoothRoute.Addin.dll') or
          FileExists(ExpandConstant('{userappdata}\Autodesk\Revit\Addins\2026\SmoothRoute.addin'))) then
    Exit;

  BackupDir := ExpandConstant('{localappdata}\SmoothRoute\Backups\2026\') +
               GetDateTimeString('yyyymmdd-hhnnss', '-', ':');
  CreateDir(BackupDir);

  BackupOne(AppDir + '\SmoothRoute.Addin.dll', BackupDir + '\SmoothRoute.Addin.dll');
  BackupOne(AppDir + '\SmoothRoute.Addin.pdb', BackupDir + '\SmoothRoute.Addin.pdb');
  BackupOne(AppDir + '\SmoothRoute.Addin.deps.json', BackupDir + '\SmoothRoute.Addin.deps.json');
  BackupOne(AppDir + '\SmoothRoute.Addin.runtimeconfig.json', BackupDir + '\SmoothRoute.Addin.runtimeconfig.json');
  BackupOne(ExpandConstant('{userappdata}\Autodesk\Revit\Addins\2026\SmoothRoute.addin'),
            BackupDir + '\SmoothRoute.addin');
end;

procedure WriteManifest;
var
  PowerShellPath, ScriptPath, ManifestPath, AssemblyPath, Params: String;
  ResultCode: Integer;
  Ok: Boolean;
begin
  { Written by the shipped write-manifest.ps1 helper, not Inno's
    SaveStringToFile: the manifest must be UTF-8 (no BOM), exactly like
    Install-Revit.ps1 writes it. Windows file names cannot contain a
    double quote, so quoting the params below is safe. }
  PowerShellPath := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
  ScriptPath := ExpandConstant('{app}\write-manifest.ps1');
  ManifestPath := ExpandConstant('{userappdata}\Autodesk\Revit\Addins\2026\SmoothRoute.addin');
  AssemblyPath := ExpandConstant('{app}\SmoothRoute.Addin.dll');

  ResultCode := -1;
  Ok := False;
  if FileExists(PowerShellPath) then
  begin
    Params := '-NoProfile -ExecutionPolicy Bypass -File "' + ScriptPath +
              '" "' + ManifestPath + '" "' + AssemblyPath + '"';
    Ok := Exec(PowerShellPath, Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode)
          and (ResultCode = 0);
  end;

  if not Ok then
    MsgBox('SmoothRoute files were copied, but Revit could not be told where to find them:'#13#10#13#10 +
           ManifestPath + #13#10#13#10 +
           'Assembly: ' + AssemblyPath + #13#10#13#10 +
           'Please send a screenshot of this message to the sender.',
           mbError, MB_OK);

  DeleteFile(ScriptPath);
end;

procedure EnsureDotNet8Runtime;
var
  RuntimePath: String;
  ResultCode: Integer;
  Ok: Boolean;
begin
  if DotNet8DesktopFound then
    Exit;

  { Bundled runtime installer, when the packager included it. Running
    Microsoft's signed installer from this per-user setup still raises
    the normal Windows permission (UAC) prompt — that is expected and
    is the only click outside Next/Finish. Runs in ssPostInstall, when
    the tmp-folder copy definitely exists. }
  RuntimePath := ExpandConstant('{tmp}\dotnet-windowsdesktop-runtime-8.0-x64.exe');
  ResultCode := -1;
  Ok := False;
  if FileExists(RuntimePath) then
  begin
    MsgBox('One more prerequisite is missing on this PC: the free ".NET 8 Desktop Runtime (x64)".'#13#10#13#10 +
           'Setup will install it now from the copy bundled in this installer. ' +
           'If Windows asks for permission, click Yes. This takes about a minute.',
           mbInformation, MB_OK);
    Ok := ShellExec('open', RuntimePath, '/install /quiet /norestart', '', SW_SHOW,
                    ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
    if ResultCode = 3010 then
      Ok := True; { ERROR_SUCCESS_REBOOT_REQUIRED: files are installed }
  end;

  if (not Ok) or (not DotNet8DesktopFound) then
    MsgBox('Note: the free ".NET 8 Desktop Runtime (x64)" could not be installed automatically.'#13#10#13#10 +
           'Revit 2026 normally includes it, so SmoothRoute will probably work fine. ' +
           'If Revit does not show SmoothRoute afterwards, install the x64 Desktop Runtime 8.0 from:'#13#10#13#10 +
           'https://dotnet.microsoft.com/en-us/download/dotnet/8.0'#13#10#13#10 +
           'and then reopen Revit. Setup will continue now.',
           mbInformation, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
    BackupPreviousInstall;

  if CurStep = ssPostInstall then
  begin
    EnsureDotNet8Runtime;
    WriteManifest;
    { Record this build's version for the exe updater. The Start-menu
      "Update SmoothRoute" shortcut is created by [Icons] and replaces
      any old source-updater shortcut of the same name. }
    CreateDir(ExpandConstant('{localappdata}\SmoothRoute\UpdaterExe'));
    SaveStringToFile(ExpandConstant('{localappdata}\SmoothRoute\UpdaterExe\version.txt'), '{#AppVersion}', False);
    MsgBox('SmoothRoute is installed.'#13#10#13#10 +
           'Now open Revit 2026 and go to Add-Ins > SmoothRoute.'#13#10#13#10 +
           'Tip: please test on a COPY of a project first.',
           mbInformation, MB_OK);
  end;
end;
