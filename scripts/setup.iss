#define AppVersion GetEnv('ANIR_VERSION')
#ifndef AppVersion
#define AppVersion '1.1.1'
#endif
[Setup]
AppId={{0E77DA0D-466B-44BF-89C7-B8B3EA7BCBF7}
AppName=ANIR PC
AppVersion={#AppVersion}
AppVerName=ANIR PC {#AppVersion}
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
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "..\out\app\AnirPC.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\out\app\WinDivert.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\out\app\WinDivert64.sys"; DestDir: "{app}"; Flags: ignoreversion restartreplace uninsrestartdelete
Source: "..\out\app\WinDivert-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\out\app\WinDivert-upstream.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\ANIR PC"; Filename: "{app}\AnirPC.exe"; WorkingDir: "{app}"

[Registry]
Root: HKLM64; Subkey: "SOFTWARE\ANIR PC\Network"; Flags: uninsdeletekey

[Code]
function RunSystem(const FileName, Args: String; var ExitCode: Integer): Boolean;
begin
  Result := Exec(ExpandConstant('{sys}\') + FileName, Args, '', SW_HIDE, ewWaitUntilTerminated, ExitCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Code: Integer;
begin
  Result := '';
  if RunSystem('sc.exe', 'query AnirPCNetwork', Code) and (Code = 0) then
    RunSystem('net.exe', 'stop AnirPCNetwork', Code);
end;

procedure CurStepChanged(Step: TSetupStep);
var Code: Integer; Cmd: String; Verb: String;
begin
  if Step <> ssPostInstall then exit;
  Verb := 'create';
  if RunSystem('sc.exe', 'query AnirPCNetwork', Code) and (Code = 0) then Verb := 'config';
  Cmd := Verb + ' AnirPCNetwork binPath= "\"' + ExpandConstant('{app}\AnirPC.exe') + '\" --service" start= auto DisplayName= "ANIR PC Network"';
  if not RunSystem('sc.exe', Cmd, Code) or (Code <> 0) then
    RaiseException('ANIR PC Network service registration failed (' + IntToStr(Code) + ').');
  RunSystem('sc.exe', 'failure AnirPCNetwork reset= 120 actions= restart/2000/restart/5000/none/0', Code);
  if not RunSystem('sc.exe', 'start AnirPCNetwork', Code) or ((Code <> 0) and (Code <> 1056)) then
    Log('ANIR PC Network service did not start: ' + IntToStr(Code));
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var Code: Integer;
begin
  if Step <> usUninstall then exit;
  RunSystem('net.exe', 'stop AnirPCNetwork', Code);
  RunSystem('sc.exe', 'delete AnirPCNetwork', Code);
end;
