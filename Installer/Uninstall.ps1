# Removes MonitorFolder for the current user. Your settings in %AppData%\MonitorFolder are kept.
$ErrorActionPreference = "SilentlyContinue"
Add-Type -AssemblyName System.Windows.Forms

$nl = (Get-UICulture).TwoLetterISOLanguageName -eq "nl"
function T($en, $nlText) { if ($nl) { $nlText } else { $en } }

$name = "MonitorFolder"
$target = Join-Path $env:LOCALAPPDATA "Programs\$name"

$answer = if ($env:MONITORFOLDER_SILENT) { "Yes" } else { [System.Windows.Forms.MessageBox]::Show(
    (T "Remove MonitorFolder from this PC?`n`nYour settings are kept." "MonitorFolder van deze pc verwijderen?`n`nJe instellingen blijven bewaard."),
    "MonitorFolder", "YesNo", "Question") }
if ($answer -ne "Yes") { exit 0 }

Get-Process -Name $name | Where-Object { $_.Path -eq (Join-Path $target "$name.exe") } | Stop-Process -Force
Start-Sleep -Milliseconds 800

Remove-Item (Join-Path ([Environment]::GetFolderPath("Programs")) "$name.lnk") -Force
Remove-Item "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$name" -Recurse -Force

# This script lives in the folder it deletes: a second process removes the folder after we have ended.
Start-Process cmd.exe -ArgumentList "/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q `"$target`"" -WindowStyle Hidden
