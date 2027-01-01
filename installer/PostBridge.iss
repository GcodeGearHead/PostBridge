#define AppVersion "2.0.1"
[Setup]
AppId={{A71E909B-E7F4-4276-83EC-157251DD7D28}
AppName=PostBridge
AppVersion={#AppVersion}
AppPublisher=GcodeGearHead
AppPublisherURL=https://github.com/GcodeGearHead/PostBridge
DefaultDirName={localappdata}\Programs\PostBridge
DefaultGroupName=PostBridge
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\artifacts\setup
OutputBaseFilename=PostBridge-2.0.1-windows-x64-Setup
SetupIconFile=..\PostBridge\PostBridge\Assets\PostBridge.ico
UninstallDisplayIcon={app}\PostBridge.exe
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
DisableProgramGroupPage=yes
[InstallDelete]
Type: files; Name: "{app}\hostfxr.dll"
Type: files; Name: "{app}\hostpolicy.dll"
Type: files; Name: "{app}\coreclr.dll"
[Files]
Source: "..\artifacts\installer-app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"
Source: "..\artifacts\dotnet-runtime-11.0.1-win-x64.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall
[Icons]
Name: "{userprograms}\PostBridge"; Filename: "{app}\PostBridge.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\PostBridge"; Filename: "{app}\PostBridge.exe"; WorkingDir: "{app}"; Tasks: desktopicon
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: checkedonce
[Run]
Filename: "{tmp}\dotnet-runtime-11.0.1-win-x64.exe"; Parameters: "/install /quiet /norestart"; StatusMsg: "Installing Microsoft .NET runtime..."; Flags: waituntilterminated
Filename: "{app}\PostBridge.exe"; Description: "Open PostBridge"; Flags: nowait postinstall skipifsilent