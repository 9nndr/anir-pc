#define AppVersion GetEnv('ANIR_VERSION')
#ifndef AppVersion
#define AppVersion '1.0.0'
#endif
[Setup]
AppId={{0E77DA0D-466B-44BF-89C7-B8B3EA7BCBF7}
AppName=ANIR PC
AppVersion={#AppVersion}
AppPublisher=ANIR
DefaultDirName={autopf}\ANIR PC
DefaultGroupName=ANIR PC
DisableDirPage=yes
UsePreviousAppDir=no
AllowNoIcons=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19041
UninstallDisplayIcon={app}\AnirPC.exe
SetupIconFile=..\src\anir.ico
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
OutputDir=..\out\dist
OutputBaseFilename=ANIR-PC-Setup-x64
CloseApplications=force
RestartApplications=no

[Languages]
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"

[Files]
Source: "..\out\app\AnirPC.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\out\app\WinDivert.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\out\app\WinDivert64.sys"; DestDir: "{app}"; Flags: ignoreversion restartreplace uninsrestartdelete
Source: "..\out\app\WinDivert-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\out\app\WinDivert-upstream.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\ANIR PC"; Filename: "{app}\AnirPC.exe"; WorkingDir: "{app}"
