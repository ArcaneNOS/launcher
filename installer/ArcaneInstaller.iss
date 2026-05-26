#define MyAppName "Arcane"
#define MyAppPublisher "ArcaneGN"
#define MyAppURL "https://arcanegn.com"
#define MyAppExeName "Arcane.App.exe"
#define DotNetRuntimeInstaller "windowsdesktop-runtime-8.0.27-win-x64.exe"

#ifndef PayloadDir
#define PayloadDir "..\artifacts\installer\payload"
#endif

#ifndef RedistDir
#define RedistDir "..\artifacts\installer\redist"
#endif

#ifndef OutputDir
#define OutputDir "..\artifacts\installer\output"
#endif

[Setup]
AppId={{6549EFAF-79F5-4F43-AF9C-16F29C82D109}
AppName={#MyAppName}
AppVersion=1.0.0
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={sd}\Arcane
DirExistsWarning=no
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=ArcaneSetup
SetupIconFile=..\Launcher.App\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
; Base-only installer (launcher + .NET runtime ~70 MB); the launcher downloads the game from
; the CDN on first run, so disk spanning is unnecessary -> single ArcaneSetup.exe.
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

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RedistDir}\{#DotNetRuntimeInstaller}"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: NeedsWindowsDesktopRuntime8

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{tmp}\{#DotNetRuntimeInstaller}"; Parameters: "/install /quiet /norestart"; StatusMsg: "Installing Microsoft .NET 8 Desktop Runtime..."; Flags: waituntilterminated; Check: NeedsWindowsDesktopRuntime8
Filename: "{app}\{#MyAppExeName}"; Parameters: "--configure-install-path ""{app}"""; StatusMsg: "Configuring Arcane Launcher..."; Flags: runhidden waituntilterminated
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent unchecked

[Code]
function StartsWith(Value: string; Prefix: string): Boolean;
begin
  Result := Copy(Value, 1, Length(Prefix)) = Prefix;
end;

function RegistryHasWindowsDesktopRuntime8(RootKey: Integer): Boolean;
var
  ValueNames: TArrayOfString;
  Index: Integer;
begin
  Result := False;
  if RegGetValueNames(
       RootKey,
       'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App',
       ValueNames) then
  begin
    for Index := 0 to GetArrayLength(ValueNames) - 1 do
    begin
      if StartsWith(ValueNames[Index], '8.0.') then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

function HasWindowsDesktopRuntime8(): Boolean;
begin
  Result := RegistryHasWindowsDesktopRuntime8(HKLM64) or
            RegistryHasWindowsDesktopRuntime8(HKLM32);
end;

function NeedsWindowsDesktopRuntime8(): Boolean;
begin
  Result := not HasWindowsDesktopRuntime8();
end;
