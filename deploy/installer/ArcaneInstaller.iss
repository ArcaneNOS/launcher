#define MyAppName "Arcane"
#define MyAppPublisher "ArcaneGN"
#define MyAppURL "https://arcanegn.com"
#define MyAppExeName "Arcane.App.exe"

#ifndef PayloadDir
#define PayloadDir "..\..\artifacts\installer\payload"
#endif

#ifndef OutputDir
#define OutputDir "..\..\artifacts\installer\output"
#endif

#ifndef AppVersion
#define AppVersion "1.2.3"
#endif

[Setup]
AppId={{6549EFAF-79F5-4F43-AF9C-16F29C82D109}
AppName={#MyAppName}
AppVersion={#AppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={sd}\Arcane
DirExistsWarning=no
DisableDirPage=no
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=ArcaneSetup
SetupIconFile=..\..\src\Launcher.App\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
; Base-only installer with a self-contained launcher payload; the launcher downloads
; the game from the CDN on first run, so disk spanning is unnecessary -> single ArcaneSetup.exe.
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
CloseApplications=yes
RestartIfNeededByRun=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Dirs]
Name: "{app}"; Permissions: users-modify

[InstallDelete]
; Remove stale launcher/runtime sidecars from older builds before copying the clean
; self-contained launcher payload.
Type: files; Name: "{app}\Arcane.*.dll*"
Type: files; Name: "{app}\Arcane.App.deps.json"
Type: files; Name: "{app}\Arcane.App.runtimeconfig.json"
Type: files; Name: "{app}\CommunityToolkit.Mvvm.dll"
Type: files; Name: "{app}\NuGet.Versioning.dll"
Type: files; Name: "{app}\Velopack.dll"
Type: files; Name: "{app}\Wpf.Ui*.dll"
Type: files; Name: "{app}\System.dll"
Type: files; Name: "{app}\System.*.dll"
Type: files; Name: "{app}\Microsoft.*.dll"
Type: files; Name: "{app}\Presentation*.dll"
Type: files; Name: "{app}\WindowsBase.dll"
Type: files; Name: "{app}\Accessibility.dll"
Type: files; Name: "{app}\api-ms-win-*.dll"
Type: files; Name: "{app}\clretwrc.dll"
Type: files; Name: "{app}\clrgc.dll"
Type: files; Name: "{app}\clrjit.dll"
Type: files; Name: "{app}\coreclr.dll"
Type: files; Name: "{app}\createdump.exe"
Type: files; Name: "{app}\D3DCompiler_47_cor3.dll"
Type: files; Name: "{app}\DirectWriteForwarder.dll"
Type: files; Name: "{app}\hostfxr.dll"
Type: files; Name: "{app}\hostpolicy.dll"
Type: files; Name: "{app}\mscordaccore*.dll"
Type: files; Name: "{app}\mscordbi.dll"
Type: files; Name: "{app}\mscorlib.dll"
Type: files; Name: "{app}\mscorrc.dll"
Type: files; Name: "{app}\msquic.dll"
Type: files; Name: "{app}\netstandard.dll"
Type: files; Name: "{app}\PenImc_cor3.dll"
Type: files; Name: "{app}\PresentationNative_cor3.dll"
Type: files; Name: "{app}\vcruntime140_cor3.dll"
Type: files; Name: "{app}\wpfgfx_cor3.dll"
Type: filesandordirs; Name: "{app}\runtimes"
Type: filesandordirs; Name: "{app}\cs"
Type: filesandordirs; Name: "{app}\de"
Type: filesandordirs; Name: "{app}\es"
Type: filesandordirs; Name: "{app}\fr"
Type: filesandordirs; Name: "{app}\it"
Type: filesandordirs; Name: "{app}\ja"
Type: filesandordirs; Name: "{app}\ko"
Type: filesandordirs; Name: "{app}\pl"
Type: filesandordirs; Name: "{app}\pt-BR"
Type: filesandordirs; Name: "{app}\ru"
Type: filesandordirs; Name: "{app}\tr"
Type: filesandordirs; Name: "{app}\zh-Hans"
Type: filesandordirs; Name: "{app}\zh-Hant"

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--configure-install-path ""{app}"""; StatusMsg: "Configuring Arcane Launcher..."; Flags: runhidden waituntilterminated
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent unchecked shellexec

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  { Ensure a running old launcher cannot keep stale assemblies locked during reinstall. }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM "{#MyAppExeName}" /T', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := '';
end;
