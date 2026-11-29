# Installs MonitorFolder for the current user (no administrator rights needed).
# Runs from the self-extracting Setup.exe, which unpacks MonitorFolder.exe and Uninstall.ps1 next to this file.
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms

$nl = (Get-UICulture).TwoLetterISOLanguageName -eq "nl"
function T($en, $nlText) { if ($nl) { $nlText } else { $en } }

$name = "MonitorFolder"
$target = Join-Path $env:LOCALAPPDATA "Programs\$name"
$exe = Join-Path $target "MonitorFolder.exe"
$version = (Get-Item (Join-Path $PSScriptRoot "MonitorFolder.exe")).VersionInfo.ProductVersion -replace '[+].*$', ''

try {
    # An older copy that is running would block the copy.
    $running = Get-Process -Name $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
    if ($running) {
        $running | Stop-Process -Force
        Start-Sleep -Milliseconds 800
    }

    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item (Join-Path $PSScriptRoot "MonitorFolder.exe") $exe -Force
    Copy-Item (Join-Path $PSScriptRoot "Uninstall.ps1") (Join-Path $target "Uninstall.ps1") -Force

    # Start menu shortcut
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath("Programs")) "$name.lnk"))
    $link.TargetPath = $exe
    $link.WorkingDirectory = $target
    $link.Description = "MonitorFolder"
    $link.Save()

    # Entry in Settings > Apps (this user only)
    $key = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$name"
    New-Item -Path $key -Force | Out-Null
    $uninstall = "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$target\Uninstall.ps1`""
    $size = [int]((Get-Item $exe).Length / 1KB)
    Set-ItemProperty $key DisplayName "MonitorFolder"
    Set-ItemProperty $key DisplayVersion $version
    Set-ItemProperty $key Publisher "EdSoft"
    Set-ItemProperty $key DisplayIcon $exe
    Set-ItemProperty $key InstallLocation $target
    Set-ItemProperty $key UninstallString $uninstall
    Set-ItemProperty $key NoModify 1 -Type DWord
    Set-ItemProperty $key NoRepair 1 -Type DWord
    Set-ItemProperty $key EstimatedSize $size -Type DWord

    if ($env:MONITORFOLDER_SILENT) { exit 0 }      # for testing: no dialogs, no start
    $answer = [System.Windows.Forms.MessageBox]::Show(
        (T "MonitorFolder $version is installed.`n`nStart it now?" "MonitorFolder $version is geïnstalleerd.`n`nNu starten?"),
        "MonitorFolder", "YesNo", "Information")
    if ($answer -eq "Yes") { Start-Process $exe }
}
catch {
    [System.Windows.Forms.MessageBox]::Show(
        (T "The installation failed:`n`n" "De installatie is mislukt:`n`n") + $_.Exception.Message,
        "MonitorFolder", "OK", "Error") | Out-Null
    exit 1
}
