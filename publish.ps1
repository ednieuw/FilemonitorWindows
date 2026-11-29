# Builds MonitorFolder for Windows 10/11 and zips it, ready to give away.
#
#   .\publish.ps1                      one MonitorFolder.exe that needs nothing installed (self-contained, win-x64)
#   .\publish.ps1 -Runtime win-arm64   the same for a Windows-on-Arm PC
#   .\publish.ps1 -FrameworkDependent  a small build (a few MB) that needs the .NET Desktop Runtime on the PC
#
# Needs the .NET SDK (winget install Microsoft.DotNet.SDK.10). The result is in .\publish and in
# MonitorFolder-<version>-<runtime>.zip next to this script.
#
# The exe is not signed, so Windows SmartScreen says "Windows protected your PC" the first time:
# More info > Run anyway. Signing needs a code-signing certificate; it is not part of this script.
param(
    [string]$Runtime = "win-x64",
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Error "The .NET SDK is not installed. Install it with:  winget install Microsoft.DotNet.SDK.10"
}

$out = Join-Path $PSScriptRoot "publish"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

$selfContained = if ($FrameworkDependent) { "false" } else { "true" }
Write-Host "==> building MonitorFolder ($Runtime, self-contained: $selfContained)"
dotnet publish MonitorFolder.csproj -c Release -r $Runtime --self-contained $selfContained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=$selfContained `
    -p:DebugType=None -p:DebugSymbols=false `
    -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$version = (Select-String -Path "MonitorFolder.csproj" -Pattern '<Version>([^<]+)</Version>').Matches[0].Groups[1].Value
$zip = Join-Path $PSScriptRoot "MonitorFolder-$version-$Runtime.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $out "MonitorFolder.exe") -DestinationPath $zip

$size = [math]::Round((Get-Item (Join-Path $out "MonitorFolder.exe")).Length / 1MB, 1)
Write-Host ""
Write-Host "done: $out\MonitorFolder.exe ($size MB)"
Write-Host "      $zip"
