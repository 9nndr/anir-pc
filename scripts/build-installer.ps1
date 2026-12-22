$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if (!$env:ANIR_VERSION) { $env:ANIR_VERSION = (Select-Xml -Path (Join-Path $PSScriptRoot '..\src\AnirPC.csproj') -XPath '//Version').Node.InnerText }
Set-Location (Join-Path $PSScriptRoot '..')
New-Item -ItemType Directory -Force 'out/app','out/dependencies','out/dist' | Out-Null
function Download-Pinned($url, $file, $digest) {
  Invoke-WebRequest -UseBasicParsing $url -OutFile $file
  if ((Get-FileHash $file -Algorithm SHA256).Hash -ne $digest) { throw "Hash mismatch: $file" }
}
dotnet build src/AnirPC.csproj -c Release -o out/app /p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -ne 0) { throw 'C# build failed' }
Download-Pinned 'https://github.com/basil00/WinDivert/releases/download/v2.2.2/WinDivert-2.2.2-A.zip' 'out/dependencies/WinDivert.zip' '63cb41763bb4b20f600b6de04e991a9c2be73279e317d4d82f237b150c5f3f15'
Download-Pinned 'https://codeload.github.com/basil00/WinDivert/tar.gz/refs/tags/v2.2.2' 'out/dist/WinDivert-2.2.2-source.tar.gz' '300c1b14e08652e0f8647bf06e9b212f924af76cb2459bd0f88da481c9b08336'
Expand-Archive 'out/dependencies/WinDivert.zip' -DestinationPath 'out/dependencies' -Force
$windivert = 'out/dependencies/WinDivert-2.2.2-A'
Copy-Item "$windivert/x64/WinDivert.dll","$windivert/x64/WinDivert64.sys" out/app
Copy-Item "$windivert/LICENSE" out/app/WinDivert-LICENSE.txt
$driver = Get-AuthenticodeSignature 'out/app/WinDivert64.sys'
$driver | Format-List Status,StatusMessage,SignerCertificate
if ($driver.Status -ne 'Valid') { throw 'Driver Authenticode signature did not validate' }
@"
WinDivert 2.2.2, unchanged, loaded as a separate library.
Copyright (c) 2011-2022, basil.
This distribution uses the LGPL version 3 option. See WinDivert-LICENSE.txt.
Source: https://github.com/basil00/WinDivert/tree/v2.2.2
Release: https://github.com/basil00/WinDivert/releases/tag/v2.2.2
Windows requires an accepted kernel signature for a modified driver. An administrator can replace the library with an interface-compatible DLL. This app is not endorsed by WinDivert.
"@ | Set-Content 'out/app/WinDivert-upstream.txt' -Encoding ascii
Download-Pinned 'https://github.com/jrsoftware/issrc/releases/download/is-6_6_1/innosetup-6.6.1.exe' 'out/dependencies/innosetup.exe' 'd243ce440c02705530699554fb9612b9b2bd7a2a90629cdb7f41e66f5faeb91f'
$compilerDirectory = Join-Path (Resolve-Path 'out/dependencies').Path 'inno'
$proc = Start-Process 'out/dependencies/innosetup.exe' -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR=`"$compilerDirectory`"" -Wait -PassThru
if ($proc.ExitCode -ne 0) { throw "Installing Inno Setup returned $($proc.ExitCode)" }
& (Join-Path $compilerDirectory 'ISCC.exe') scripts/setup.iss
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed' }
$hash=(Get-FileHash 'out/dist/ANIR-PC-Setup-x64.exe' -Algorithm SHA256).Hash.ToLowerInvariant()
$sourceHash=(Get-FileHash 'out/dist/WinDivert-2.2.2-source.tar.gz' -Algorithm SHA256).Hash.ToLowerInvariant()
@("$hash  ANIR-PC-Setup-x64.exe", "$sourceHash  WinDivert-2.2.2-source.tar.gz") | Set-Content 'out/dist/SHA256SUMS.txt' -Encoding ascii
