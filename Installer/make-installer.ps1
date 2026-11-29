# Makes MonitorFolder-<version>-Setup.exe: one self-extracting installer, with the IExpress that comes with Windows.
#
#   .\Installer\make-installer.ps1
#
# Needs publish\MonitorFolder.exe (run ..\publish.ps1 first). The result is next to the zip, in the Windows folder.
# The installer is not signed, so SmartScreen says "Windows protected your PC" the first time: More info, Run anyway.
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$windows = Split-Path $here -Parent
$exe = Join-Path $windows "publish\MonitorFolder.exe"
if (-not (Test-Path $exe)) { throw "publish\MonitorFolder.exe not found. Run .\publish.ps1 first." }

$version = (Select-String -Path (Join-Path $windows "MonitorFolder.csproj") -Pattern '<Version>([^<]+)</Version>').Matches[0].Groups[1].Value
$setup = Join-Path $windows "MonitorFolder-$version-Setup.exe"
if (Test-Path $setup) { Remove-Item $setup -Force }

$work = Join-Path $env:TEMP "mf-installer-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $work | Out-Null
Copy-Item $exe $work
Copy-Item (Join-Path $here "Install.ps1") $work
Copy-Item (Join-Path $here "Uninstall.ps1") $work

# IExpress cannot handle quotes or spaces in the paths it is given: everything is built in a folder in %TEMP%.
$built = Join-Path $work "Setup.exe"
$sed = @"
[Version]
Class=IEXPRESS
SEDVersion=3
[Options]
PackagePurpose=InstallApp
ShowInstallProgramWindow=0
HideExtractAnimation=1
UseLongFileName=1
InsideCompressed=0
CAB_FixedSize=0
CAB_ResvCodeSigning=0
RebootMode=N
InstallPrompt=
DisplayLicense=
FinishMessage=
TargetName=$built
FriendlyName=MonitorFolder $version Setup
AppLaunched=powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File Install.ps1
PostInstallCmd=<None>
AdminQuietInstCmd=
UserQuietInstCmd=
SourceFiles=SourceFiles
[Strings]
FILE0="MonitorFolder.exe"
FILE1="Install.ps1"
FILE2="Uninstall.ps1"
[SourceFiles]
SourceFiles0=$work\
[SourceFiles0]
%FILE0%=
%FILE1%=
%FILE2%=
"@
$sedFile = Join-Path $work "setup.sed"
Set-Content -Path $sedFile -Value $sed -Encoding ASCII

Write-Host "==> packing (IExpress)"
$p = Start-Process "$env:WINDIR\System32\iexpress.exe" -ArgumentList "/N /Q $sedFile" -Wait -PassThru -WindowStyle Hidden
if (-not (Test-Path $built)) { throw "IExpress did not make the installer (exit code $($p.ExitCode))." }
Move-Item $built $setup -Force
Remove-Item $work -Recurse -Force
Write-Host ("done: {0} ({1} MB)" -f $setup, [math]::Round((Get-Item $setup).Length / 1MB, 1))
