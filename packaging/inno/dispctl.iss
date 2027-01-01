#ifndef AppVersion
  #define AppVersion "0.3.2"
#endif
#ifndef AppPublisher
  #define AppPublisher "dispctl"
#endif
#ifndef AppURL
  #define AppURL "https://github.com/dispctl/dispctl"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\dist"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\dist-installer"
#endif

[Setup]
AppId={{7E8E6E4A-2D3F-4A9D-8B62-9F53B9C17D01}
AppName=dispctl
AppVersion={#AppVersion}
AppVerName=dispctl {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/issues
AppUpdatesURL={#AppURL}/releases
DefaultDirName={localappdata}\dispctl\bin
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
ChangesEnvironment=yes
CloseApplications=yes
AppMutex=Local\dispctl-tray-single-instance
LicenseFile=..\..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=dispctl-v{#AppVersion}-win-x64-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern dynamic
UninstallDisplayIcon={sys}\imageres.dll,109

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "addtopath"; Description: "Add dispctl to your user PATH (recommended)"; Flags: checkedonce
Name: "startup"; Description: "Start dispctl in the system tray when I sign in"; Flags: checkedonce

[Files]
Source: "{#SourceDir}\dispctl.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\dispctlw.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\dispctl-tray.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\examples\profiles.example.json"; DestDir: "{app}\examples"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\dispctl"; Filename: "{app}\dispctl-tray.exe"; IconFilename: "{sys}\imageres.dll"; IconIndex: 109; Comment: "Launch dispctl display profile tray picker"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "dispctl-tray"; ValueData: """{app}\dispctl-tray.exe"""; Tasks: startup; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "dispctl-tray"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\dispctl-tray.exe"; Description: "Launch dispctl in the system tray"; Flags: nowait postinstall skipifsilent

[Code]
const
  EnvKey = 'Environment';

function PathContainsEntry(const PathValue, Entry: string): Boolean;
var
  NormalizedPath, NormalizedEntry: string;
begin
  NormalizedPath := ';' + Uppercase(PathValue) + ';';
  NormalizedEntry := ';' + Uppercase(RemoveBackslashUnlessRoot(Entry)) + ';';
  Result := Pos(NormalizedEntry, NormalizedPath) > 0;
  if not Result then
  begin
    NormalizedEntry := ';' + Uppercase(AddBackslash(Entry)) + ';';
    Result := Pos(NormalizedEntry, NormalizedPath) > 0;
  end;
end;

procedure AddDirToUserPath(const DirToAdd: string);
var
  CurrentPath: string;
begin
  if not RegQueryStringValue(HKEY_CURRENT_USER, EnvKey, 'Path', CurrentPath) then
    CurrentPath := '';

  if PathContainsEntry(CurrentPath, DirToAdd) then
    exit;

  if (CurrentPath <> '') and (Copy(CurrentPath, Length(CurrentPath), 1) <> ';') then
    CurrentPath := CurrentPath + ';';

  CurrentPath := CurrentPath + DirToAdd;
  RegWriteExpandStringValue(HKEY_CURRENT_USER, EnvKey, 'Path', CurrentPath);
end;

procedure RemoveDirFromUserPath(const DirToRemove: string);
var
  CurrentPath, Segment, NewPath, TargetNoSlash, TargetSlash: string;
  P: Integer;
begin
  if not RegQueryStringValue(HKEY_CURRENT_USER, EnvKey, 'Path', CurrentPath) then
    exit;

  TargetNoSlash := Uppercase(RemoveBackslashUnlessRoot(DirToRemove));
  TargetSlash := Uppercase(AddBackslash(DirToRemove));
  NewPath := '';

  while CurrentPath <> '' do
  begin
    P := Pos(';', CurrentPath);
    if P > 0 then
    begin
      Segment := Copy(CurrentPath, 1, P - 1);
      Delete(CurrentPath, 1, P);
    end
    else
    begin
      Segment := CurrentPath;
      CurrentPath := '';
    end;

    if (Uppercase(Segment) <> TargetNoSlash) and (Uppercase(Segment) <> TargetSlash) then
    begin
      if (NewPath <> '') and (Segment <> '') then
        NewPath := NewPath + ';';
      if Segment <> '' then
        NewPath := NewPath + Segment;
    end;
  end;

  RegWriteExpandStringValue(HKEY_CURRENT_USER, EnvKey, 'Path', NewPath);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('addtopath') then
    AddDirToUserPath(ExpandConstant('{app}'));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RemoveDirFromUserPath(ExpandConstant('{app}'));
end;
