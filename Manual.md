# MonitorFolder for Windows: user manual

Version 1.0.0 · EdSoft 2026 · Windows 10 and 11 (64-bit)

MonitorFolder watches a folder, a whole disk or a network share, and logs every change in colour as it happens:
which file was changed, added, deleted or renamed, and when.

| Kind | Colour in the log |
|---|---|
| **Changed** | ordinary text colour |
| **Added** | green |
| **Deleted** | red |
| **Renamed** | blue |

---

## 1. Installing

Two downloads are offered:

* **`MonitorFolder-1.0.0-Setup.exe`**: the installer. Run it and follow the prompts. MonitorFolder is installed for the
  current user (no administrator rights needed), a shortcut is placed in the Start menu, and an entry is added to
  *Settings ▸ Apps ▸ Installed apps*. The installer offers to start the program at the end.
* **`MonitorFolder-1.0.0-win-x64.zip`**: a single `MonitorFolder.exe` that needs no installation. Unzip it anywhere and
  double-click the file.

Nothing else has to be installed; the .NET runtime is part of the program.

**The SmartScreen message.** The program is not digitally signed, so Windows may show *Windows protected your PC* the
first time. Choose **More info**, then **Run anyway**.

**Uninstalling.** *Settings ▸ Apps ▸ Installed apps ▸ MonitorFolder ▸ Uninstall*. The program and its shortcut are
removed; the settings in `%AppData%\MonitorFolder` are kept, so a later installation picks up where this one stopped.

---

## 2. Starting and choosing a folder

On the first start no folder is chosen. A folder can be chosen in four ways:

* Click **Choose Folder…** and select a folder.
* Type or paste a path in the *Monitored path* box and press **Enter**, for example `D:\Data` or `\\nas\share`.
* Drop a folder from Explorer onto the window.
* Start the program with the folder as argument: `MonitorFolder.exe D:\Data`.

Everything below the chosen folder is watched as well. A whole disk (`C:\`) can be watched, but it is busy: see the
exclude list in section 7.

With no argument, the program opens the folder of last time. Previously watched folders are listed under
**Options ▸ Recent addresses**.

The line under the path says what the program is doing: *live events*, how long it has been watching, the number of
exclusions, and whether logging to a file is on.

---

## 3. The main window

From top to bottom:

1. **Monitored path** with the buttons **Choose Folder…**, **Options** and **Details**.
2. **Status line**: *live events · Watching for 20 seconds*.
3. **The last event of each kind**: four lines (Changed, Added, Deleted, Renamed) with the most recent event of that
   kind. They are empty until something happens, and are cleared by **Clear**.
4. **Fill bar**, and the buttons **Filter**, **Save** and **Clear**. The bar shows how full the log is.
5. **The log**: one line per event, newest at the bottom.
6. **Deleted files**: a separate list that keeps only the deletions, so they do not get lost between other lines.
7. **Eight LEDs** at the bottom.

### The log

Each line reads `Kind: date time |full path`. A rename also shows the old name: `(was …)`.

* The log scrolls along with the newest line. Scrolling up stops that; the **Latest** button appears and jumps back.
* The number of lines is limited (see *Lines in the log* in section 6). When older lines have been dropped, the notice
  **Too many lines. Last N shown.** appears above the log. The statistics in the details panel and the log file
  still count every event.
* **Bursts.** Ten or more events of one kind in one folder, close together, are combined into one line such as
  `400 items in D:\photos\2026`. Click **▸ show** to unfold it. This can be switched off with *Combine bursts into one
  line*.
* **Right-click a line** for: *Copy Path*, *Show in Explorer*, and the exclusion commands *Exclude Folder*, *Exclude
  Folders Named* and *Exclude Files Named* (or *Exclude “*.ext” Files*).

### The LEDs

Every event flashes the next LED in the colour of the event (green added, red deleted, blue renamed, white changed,
amber for a notice). While the folder is quiet, the first LED breathes slowly: the program is alive and watching.

### Filter, Save and Clear

* **Filter** (Ctrl+Shift+F) shows only chosen kinds, and/or only paths that contain some text. Only the screen is
  filtered; the totals and the log file are not. **Reset** switches the filter off.
* **Save** (Ctrl+S) saves the lines on show to a file, as **CSV** (for Excel) or as **text**.
* **Clear** (Ctrl+K) empties the log, the list of deleted files and the four last-event lines. The statistics in the
  details panel are not reset.

---

## 4. The details panel

The **Details** button shows or hides a panel on the right.

| Card | Content |
|---|---|
| Status | state, mode (live events or scanning), how long the folder has been watched, the number of exclusion rules, log-file state |
| Totals since start | Changed / Added / Deleted / Renamed counters in the log colours, the total, events this minute and the busiest minute |
| Activity | chart of the events per minute over the last hour |
| Busiest folders | the folders with the most events |
| Types | the commonest file types |

The numbers live in memory and start again when another folder is chosen.

---

## 5. Notification area

With **Options ▸ Keep monitoring in the notification area when the window is closed** switched on, closing the window
only hides it. The icon stays next to the clock, shows how many events came in since the window was last in front, and
carries the alert notifications (section 8). Its menu has **Show Window** and **Quit MonitorFolder**.

With the option off, closing the window ends the program.

---

## 6. The Options menu

| Item | What it does |
|---|---|
| Choose Folder… | as the button |
| Recent addresses | the folders watched before |
| Show Folder in Explorer | opens the watched folder |
| Exclude List… | things to ignore (section 7) |
| Alerts… | notifications (section 8) |
| Log to File… | a daily log file (section 9) |
| Lines in the log | 500, 1,000 (default), 2,500 or 5,000 lines on screen |
| Live events for network folders | see section 10 |
| Full scan of big shares every … | see section 10 |
| Check network folders every … | see section 10 |
| Appearance | **Follow Windows**, **Light** or **Dark**. The default is Dark; the choice is remembered |
| Combine bursts into one line | on by default |
| Keep monitoring in the notification area … | see section 5 |
| Quit MonitorFolder | ends the program |

Dutch or English follows the Windows display language.

---

## 7. The exclude list

Watching a whole disk or a busy share produces a flood of events that do not matter. The exclude list names what to
ignore. It belongs to the folder being watched, and is kept between runs. Changes take effect when **Done** is pressed.

One rule per line:

| Rule | Example | Meaning |
|---|---|---|
| a name or pattern, no slash | `Caches`, `*.tmp`, `~$*` | any file or folder with that name anywhere below the watched folder. `*` and `?` work; case is ignored |
| a relative path | `Projects\Old`, `.\photos` | relative to the watched folder. `.\photos` is only the one at the top; a bare `photos` matches any folder of that name |
| an absolute path | `D:\Temp`, `\\srv\share\x` | that exact folder |

Slash and backslash are the same. An excluded folder is skipped together with everything in it.

**Suggestions** add ready-made sets: *Windows system noise*, *Office and Windows leftovers*, *Mac and NAS leftovers*,
*Home Assistant* and *Developer folders*. **Add Folder…** picks a folder with the folder dialog.

**Use for New Folders** makes the current list the template for every folder watched for the first time. Alerts are
never copied.

If the rules cover the whole watched folder, the program warns that nothing will be reported.

---

## 8. Alerts

An alert is a notification when an event of a chosen kind happens on a path that contains some text. Example: *Deleted*,
text `Invoices`: a notification appears whenever something is deleted from a path containing "Invoices". Leave the text
empty to match every path.

**Options ▸ Alerts…** ▸ **Add Alert**, then choose the kinds and (optionally) the text. Alerts belong to the folder being
watched.

A rule notifies at most once every 30 seconds. What happens in between arrives as one notification with a count. The
notifications are Windows notifications: they appear only if notifications are not blocked for the program and *Do not
disturb* (Focus assist) is off.

---

## 9. Log to File

**Options ▸ Log to File…** writes every event to a file, as a record that outlasts the screen.

* Switch on **Write every event to a file** and choose the folder for the files.
* There is one file per day: `MonitorFolder log <watched folder> <date>.csv` (or `.log` for the text format).
* **Format**: CSV (opens in Excel) or text. The event names in the files are always English, whatever the language of
  the screen.
* Every event is written, also those the screen dropped or combined into a burst.
* The files are written by a thread of their own, so a slow network drive never stalls the window.
* If the log folder lies inside the watched folder, the log files are left out of the watching, so they do not report
  themselves.

If writing fails (disk full, share gone), the status line says *log file problem*.

---

## 10. Network folders

A network folder is a path such as `\\nas\share` or a drive letter mapped to a share.

**Live events (default).** Windows asks the file server to report changes, also those made by other computers. This is
nearly free: no processor time and no network traffic until something happens, and the report is immediate. Two
limits: the system's buffer for these reports is small over a network (64 KB), so a sudden flood of changes can
overflow it. The log then says *The system dropped some events; recent changes may be missing*. And some NAS devices
do not announce changes made on the device itself.

**Scanning.** If events are missing, switch off **Options ▸ Live events for network folders**. The program then scans
the folder every few seconds and compares with the scan before.

* **Check network folders every …**: 2, 5 (default), 10, 30 or 60 seconds.
* A change shows up after at most one interval, and the time in the log is when it was *seen*. A file created and
  deleted between two scans is never seen.
* The first scan of a big share takes a while; the status line says *scanning… 3,200 items so far, 2 m 10 s*. Until it
  has finished, nothing can be reported. The log then says *Scan complete*.
* **Full scan of big shares every …** (1, 5, 15 or 30 minutes, or *Quick checks off*): once a full scan takes two seconds
  or more, the checks in between are *quick*: only folders whose modification time changed are read again. A full scan
  still happens every N minutes, because a file rewritten in place does not change its folder's time. The status line
  then says *quick checks every 5 s, full scan every 5 min*. With *Quick checks off*, every check reads everything.
* Renames are recognised by size and modification time. If that is not unambiguous, the log shows *Deleted* and
  *Added* instead of *Renamed*.

Changing these options restarts the scanning with a new first scan. Scanning applies to network folders only; local
disks always use live events.

**When the share goes away**, the log says *Folder is not available* once (not a thousand deletions), the program retries
every few seconds, and says *Folder is available again* when it is back.

---

## 11. Settings and files

| What | Where |
|---|---|
| Settings (folders, exclude lists, alerts, options) | `%AppData%\MonitorFolder\settings.json` |
| Log files | the folder chosen under *Log to File* |
| The program (installer) | `%LocalAppData%\Programs\MonitorFolder` |

To start afresh, close the program and delete `settings.json`.

---

## 12. Keyboard shortcuts

| Keys | Action |
|---|---|
| Ctrl+S | Save the lines on show |
| Ctrl+K | Clear |
| Ctrl+Shift+F | Show or hide the filter |
| Enter (in the path box) | Start watching the typed path |

---

## 13. Troubleshooting

| Symptom | Cause and remedy |
|---|---|
| *Windows protected your PC* | The program is not signed. **More info ▸ Run anyway** |
| *folder not available* | The folder or share cannot be read. Check the connection and permissions; the program retries by itself |
| Nothing is reported on a whole disk | The exclude rules may cover the whole folder (a warning is shown), or the events are on filtered kinds: press **Reset** in the filter |
| Far too many events on `C:\` | Add the suggestions *Windows system noise* and *Office and Windows leftovers* to the exclude list |
| Events from another computer are missing on a share | Switch off *Live events for network folders* (section 10) |
| *The system dropped some events* | A burst of changes overflowed the system buffer. Exclude noisy folders, or use scanning for that share |
| No alert notifications | Windows notifications are blocked for the program, or *Do not disturb* is on |
| The log shows fewer lines than expected | The line limit was reached; raise *Lines in the log*, or use *Log to File* for a complete record |

---

## 14. About

MonitorFolder was first written by EdSoft in 2011 (C#, Windows Forms). This version was written in 2026
for Windows 10 and 11 and has the features of the Mac and iOS version.
