; KasapPOS - Inno Setup 6 kurulum tanımı
; Derlemek için:
;   iscc.exe installer\KasapPOS.iss /DMyAppVersion=1.1.0 /DSourceDir="C:\...\dist\KasapPOS-1.1.0-win-x64"
;
; Not: Veritabanı %LOCALAPPDATA%\KasapPOS altında tutulur. Kurulum ve
; kaldırma işlemleri bu klasöre dokunmaz; yedekler de korunur.

#define MyAppName "KasapPOS"
#define MyAppPublisher "KasapPOS"
#define MyAppExeName "KasapPOS.WPF.exe"

#ifndef MyAppVersion
  #define MyAppVersion "1.1.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\dist\KasapPOS-1.1.0-win-x64"
#endif

[Setup]
AppId={{B6C0E1D2-1F3A-4B5C-8D7E-9F0A1B2C3D4E}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}
DefaultDirName={localappdata}\Programs\KasapPOS
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=KasapPOS-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}
MinVersion=10.0
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=yes
AllowNoIcons=yes

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{#MyAppName} Kaldır"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

; Veritabanı ve yedekler kullanıcı verisidir; kaldırma sırasında silinmez.
[UninstallDelete]
Type: filesandordirs; Name: "{app}\logs"
