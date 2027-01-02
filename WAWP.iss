#define public Dependency_NoExampleSetup
#include ".\InnoDependencyInstaller\CodeDependencies.iss"

[Setup]
#define MyAppSetupName 'WAWP'
#define MyAppVersion '1.23.0'
#define MyAppPublisher 'WAWP'
#define MyAppCopyright 'Soneliem, PWall and the WAWP contributors'
#define MyAppURL 'https://github.com/ssw236/WAWP'

; WAWP used to be NOWT. Keeping NOWT's ID (Inno used the app name when none was given) makes this
; upgrade an existing NOWT install, in its folder and as one entry in Apps, instead of installing
; WAWP next to it.
AppId=NOWT
AppName={#MyAppSetupName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppSetupName} {#MyAppVersion}
AppCopyright={#MyAppCopyright}
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
OutputBaseFilename={#MyAppSetupName}
DefaultGroupName={#MyAppSetupName}
; Not NOWT's Start menu folder from before the rename.
UsePreviousGroup=no
DefaultDirName={autopf}\{#MyAppSetupName}
UninstallDisplayIcon={app}\WAWP.exe
; Has Windows show the new icon when an older version is replaced.
ChangesAssociations=yes
SetupIconFile=..\WAWP\Assets\logo.ico
SourceDir=inno
OutputDir=out
AllowNoIcons=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

; remove next line if you only deploy 32-bit binaries and dependencies
ArchitecturesInstallIn64BitMode=x64

[Languages]
Name: en; MessagesFile: "compiler:Default.isl"

[Files]
;#ifdef UseDirectX
;Source: "dxwebsetup.exe"; Flags: dontcopy noencryption
;#endif

Source: "WAWP.exe"; DestDir: "{app}"; DestName: "WAWP.exe"; Check: Dependency_IsX64; Flags: ignoreversion

; What NOWT installed before the rename: its exe and its shortcuts.
[InstallDelete]
Type: files; Name: "{app}\NOWT.exe"
Type: filesandordirs; Name: "{userprograms}\NOWT"
Type: filesandordirs; Name: "{commonprograms}\NOWT"
Type: files; Name: "{userdesktop}\NOWT.lnk"
Type: files; Name: "{commondesktop}\NOWT.lnk"

[Icons]
Name: "{group}\{#MyAppSetupName}"; Filename: "{app}\WAWP.exe"
Name: "{group}\{cm:UninstallProgram,{#MyAppSetupName}}"; Filename: "{uninstallexe}"; IconFilename: "{app}\WAWP.exe"
Name: "{userdesktop}\{#MyAppSetupName}"; Filename: "{app}\WAWP.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Run]
Filename: "{app}\WAWP.exe"; Description: "{cm:LaunchProgram,{#MyAppSetupName}}"; Flags: nowait postinstall skipifsilent
; Run silently (as WAWP's own updater and older versions' update prompt do), there's no last page
; to tick "Launch WAWP" on, so WAWP is simply reopened.
Filename: "{app}\WAWP.exe"; Flags: nowait runasoriginaluser; Check: WizardSilent

[Code]
function InitializeSetup: Boolean;
begin
  Dependency_AddDotNet100Desktop;
  Result := True;
end;
