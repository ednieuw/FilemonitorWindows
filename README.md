# MonitorFolder for Windows 10 and 11

## [The manual](Manual.md)

The Windows version of MonitorFolder: it watches a folder, a disk or a network share and logs every
change in colour. It is a new C# program, not a patch of the 2011-2018 WinForms one: same idea and same
colours, with the features of the Mac and iOS version, and the Fluent look of Windows 11 (rounded controls,
your accent colour, light or dark).

Version 1.0.0 · .NET 10 · WPF · Windows 10 and 11 · GPL-3.0. The user manual is in [Manual.md](Manual.md).
![Filemonitor W11](Pics/FilemonitorW11.jpg "Filemonitor W11")
## Build

You need the .NET SDK, once:

```powershell
winget install Microsoft.DotNet.SDK.10
```

Then, in this folder:

```powershell
dotnet run                 # build and start, for trying it out
.\publish.ps1              # one MonitorFolder.exe that needs nothing installed, plus a zip
```

For a downloadable installer run `.\Installer\make-installer.ps1` after `publish.ps1`: it makes
`MonitorFolder-<version>-Setup.exe` with the IExpress that comes with Windows (no extra tools). The Setup installs for
the current user in `%LocalAppData%\Programs\MonitorFolder` (no administrator rights), adds a Start menu shortcut and
an entry in Settings > Apps for uninstalling; settings in `%AppData%\MonitorFolder` are kept. Not signed (SmartScreen).

Or open `MonitorFolder.csproj` in a Visual Studio that supports .NET 10 (Visual Studio 2026) and press F5.

`publish.ps1 -Runtime win-arm64` builds for a Windows-on-Arm PC; `-FrameworkDependent` gives a
small build that needs the .NET Desktop Runtime. The exe is not signed, so SmartScreen says
"Windows protected your PC" the first time: More info, Run anyway.

**Other .NET versions.** The project targets `net10.0-windows` (long-term support). For .NET 9 change
`TargetFramework` to `net9.0-windows`. For .NET 8 change it to `net8.0-windows` and delete
`ThemeMode="System"` from `App.xaml`; the app then has the classic WPF look. Nothing else changes.

## Use

Start it, choose a folder (or type or paste one, `D:\Data` or `\\nas\share`, and press Enter, or drop a
folder on the window). Like the original it also takes the folder as an argument:

```
MonitorFolder.exe D:\Data
```

With no argument it opens the folder of last time. Dutch or English follows the Windows display language.

## What it does

* **Colour log** with the newest line in view until you scroll up; the **Latest** button brings you back.
  Added is green, Deleted red, Renamed blue, Changed the ordinary text colour; in dark mode lighter twins.
* **Line limit** (500, 1000, 2500, 5000): older lines are dropped and the log says
  "Too many lines. Last N shown."
* **Bursts**: ten or more events of one kind in one folder become one line
  (`400 items in D:\photos\2026`); **▸ show** unfolds it. Can be switched off in Options.
* **Deleted files** list below the log, and the **last event of each kind** above it, as in the original.
* **Eight LEDs**: every event flashes the next one, in the colour of the event; the first one breathes
  slowly while the folder is quiet.
* **Details panel** (right): state, how long it has been watching, totals per kind, this minute and the busiest
  minute, a chart of the last hour, the busiest folders and the commonest file types.
* **Filter** by kind and by text in the path (Ctrl+Shift+F). **Save** the lines on show as CSV or text (Ctrl+S).
  **Clear** (Ctrl+K).
* **Right-click** a line: copy the path, show it in Explorer, or exclude its folder, its name or its extension.
* **Exclude list** per folder (names and patterns such as `*.tmp`, relative paths such as `.\photos`, absolute
  paths), with suggestions for Windows noise, Office leftovers, Mac/NAS leftovers, Home Assistant and developer folders.
  A new folder starts from a template ("Use for New Folders").
* **Alerts** per folder: a notification when an event of a chosen kind happens on a path containing some text.
  At most one per rule per 30 seconds; what happens in between arrives as one notification with a count.
* **Log to File**: every event goes to a daily file, `MonitorFolder log <folder> <date>.csv` (or `.log`),
  written on a thread of its own so a slow network drive never stalls the screen.
* **Notification area**: with *Keep monitoring in the notification area* on, closing the window only hides it;
  the icon shows how many events came in since you looked, and carries the alert notifications.

Settings live in `%AppData%\MonitorFolder\settings.json`.

## How it differs from the Mac version

| | Mac / iOS | Windows |
|---|---|---|
| How changes are found | FSEvents for local disks, scanning every few seconds for network shares | `FileSystemWatcher` for everything, also network shares (Windows asks the file server to report changes). Optional: Options ▸ *Live events for network folders* off scans a share every few seconds, as the Mac does |
| Big shares | quick checks and a parallel full scan | the same when scanning is on (`Engine/NetworkPoller.cs`); with live events not needed |
| Lost events | cannot happen | the watcher's buffer (64 KB, the most Windows allows over a network) can overflow in a burst; the log then says "The system dropped some events" |
| Share goes away | "Folder not available", retried | the same: it retries every 5 seconds and says "Folder is available again" |
| Menu bar | menu bar item | notification-area icon |

What the engine does on top of the plain `FileSystemWatcher` (`Engine/FolderMonitor.cs`): the watcher's own
handlers only queue the raw event, so a slow share can never make the buffer overflow because we were busy;
the same path is reported as *Changed* at most once per 2 seconds (one write raises several events); a change
of a folder's own time is not reported; a folder that appears or disappears is told apart by asking the file
system or by what was seen before.

## Files

| File | What |
|---|---|
| `Engine/` | Everything without a window: `FolderMonitor` (the watching), `ExcludeRules`, `EventFilter`, `EventDigest` (bursts), `ActivityStats`, `FileLogger`, `Settings` (settings, alerts) |
| `MainWindow.xaml(.cs)` | The window and everything that ties the engine to the screen |
| `LogView.cs` | The colour log on a `RichTextBox`: following the newest line, unfolding bursts |
| `LedStrip.cs`, `InspectorPanel.cs` | The LEDs and the details panel with its chart |
| `Engine/NetworkPoller.cs` | Scanning of network folders: full scans, quick checks, snapshot comparison (port of the Mac engine) |
| `Installer/` | `make-installer.ps1` builds a per-user `Setup.exe` with IExpress; `Install.ps1` and `Uninstall.ps1` are what it runs |
| `FolderSettingsWindow.xaml(.cs)` | Exclude list, alerts and Log to File |
| `TrayIcon.cs` | The notification-area icon (the one Windows Forms control in the program) |
| `Loc.cs` | English and Dutch; the English text is the key, a missing translation shows English |
| `Theme.cs` | The log colours and light/dark detection |

## Not done

No code signing (SmartScreen warns on the first run). No unit tests: the Mac engine has 102, and the C# engine is a
port of the same logic, so those tests are the obvious ones to port. An app icon in the Windows style (the Mac
icon is used as is). Scanning of network folders has been tried against a local administrative share only, not
against a real NAS.
