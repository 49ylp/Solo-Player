#define MyAppName "Solo Player"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Solo Player"
#define MyAppExeName "SoloPlayer.exe"

[Setup]
AppId={{8B19D20A-24E6-4F64-B977-9E4931CE1C3D}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
OutputDir=F:\
OutputBaseFilename=Solo-Player-Setup
Compression=lzma2/ultra64
SolidCompression=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
SetupIconFile=F:\Binji Player\installer\mpv-icon.ico
UninstallDisplayIcon={app}\installer\mpv-icon.ico
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64
DisableDirPage=no
DisableProgramGroupPage=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "contextmenu"; Description: "Add 'Play with Solo Player' to right-click context menu"; GroupDescription: "Windows Integration:"
Name: "fileassoc"; Description: "Associate with common media formats (MP4, MKV, AVI, etc.)"; GroupDescription: "File Associations:"

[Files]
Source: "F:\Binji Player\mpv.exe"; DestDir: "{app}"; DestName: "SoloPlayer.exe"; Flags: ignoreversion
Source: "F:\Binji Player\mpv.exe"; DestDir: "{app}"; DestName: "mpv.exe"; Flags: ignoreversion
Source: "F:\Binji Player\mpv.com"; DestDir: "{app}"; Flags: ignoreversion
Source: "F:\Binji Player\d3dcompiler_43.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "F:\Binji Player\vulkan-1.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "F:\Binji Player\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "F:\Binji Player\installer\mpv-icon.ico"; DestDir: "{app}\installer"; Flags: ignoreversion
Source: "F:\Binji Player\portable_config\*"; DestDir: "{app}\portable_config"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "cache\shader_*,watch_later\*"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\installer\mpv-icon.ico"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\installer\mpv-icon.ico"; Tasks: desktopicon

[Registry]
; Context menu for folders
Root: HKA; Subkey: "Software\Classes\Directory\shell\SoloPlayer"; ValueType: string; ValueData: "Play with Solo Player"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\Directory\shell\SoloPlayer"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\installer\mpv-icon.ico"""; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\Directory\shell\SoloPlayer\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey; Tasks: contextmenu

; Context menu for video files
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\video\shell\SoloPlayer"; ValueType: string; ValueData: "Play with Solo Player"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\video\shell\SoloPlayer"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\installer\mpv-icon.ico"""; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\video\shell\SoloPlayer\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey; Tasks: contextmenu

; Context menu for audio files
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\audio\shell\SoloPlayer"; ValueType: string; ValueData: "Play with Solo Player"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\audio\shell\SoloPlayer"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\installer\mpv-icon.ico"""; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\audio\shell\SoloPlayer\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey; Tasks: contextmenu

; SoloPlayer.AssocFile ProgID
Root: HKA; Subkey: "Software\Classes\SoloPlayer.AssocFile"; ValueType: string; ValueData: "Solo Player Media File"; Flags: uninsdeletekey; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\SoloPlayer.AssocFile\DefaultIcon"; ValueType: string; ValueData: "{app}\installer\mpv-icon.ico,0"; Flags: uninsdeletekey; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\SoloPlayer.AssocFile\shell\open\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey; Tasks: fileassoc

; File Associations
Root: HKA; Subkey: "Software\Classes\.mp4\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.mkv\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.avi\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.webm\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.mov\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.wmv\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.flv\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.ts\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.m4v\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.mp3\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.flac\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.wav\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.aac\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKA; Subkey: "Software\Classes\.ogg\OpenWithProgids"; ValueType: none; ValueName: "SoloPlayer.AssocFile"; Flags: uninsdeletevalue; Tasks: fileassoc

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
