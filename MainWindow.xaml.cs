using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using MonitorFolder.Engine;

namespace MonitorFolder;

/// <summary>
/// The window of the app: the folder to watch, the colour log, the list of deleted files, the LEDs and
/// the details panel. The watching itself is <see cref="FolderMonitor"/>; this class turns what it
/// reports into lines, statistics, notifications and files.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly FolderMonitor _monitor = new();
    private readonly LogView _log;
    private readonly LogView _deleted;
    private readonly TrayIcon _tray = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };

    private readonly List<LogLine> _lines = new();          // everything the log keeps, shown or not
    private readonly List<LogLine> _deletedLines = new();
    private readonly EventFilter _filter = new();
    private readonly Dictionary<ChangeKind, ChangeEvent> _lastEvents = new();

    private AlertEngine _alerts = new();
    private ActivityStats? _stats;
    private FolderSettings _folderSettings = new();
    private ExcludeRules _rules = ExcludeRules.Empty;
    private FileLogger? _fileLogger;
    private string? _logStatus;
    private bool _logFailed;
    private string? _root;
    private DateTime? _since;
    private MonitorState _state = MonitorState.Starting;
    private string? _problem;
    private bool _truncated;
    private bool _quitting;
    private bool _ready;
    private int _unread;

    public MainWindow(string[] args)
    {
        InitializeComponent();

        Title = Loc.F("MonitorFolder  Version: {0}  EdSoft 2026", VersionText());
        PathBox.ToolTip = Loc.T(@"Type or paste a folder, a disk or a network share (\\server\share) and press Enter, or drop a folder on the window.");

        _log = new LogView(LogBox);
        _deleted = new LogView(DeletedBox);
        // An empty menu of our own, so the text box does not show its Cut/Paste menu; filled when it opens.
        LogBox.ContextMenu = new ContextMenu();
        _log.FollowingChanged += () => LatestButton.Visibility = _log.Following ? Visibility.Collapsed : Visibility.Visible;
        _log.ExpandRequested += Expand;

        RestorePlacement();
        DetailsButton.IsChecked = _settings.ShowDetails;
        ApplyDetailsVisibility();

        _monitor.EventsReady += batch => Dispatcher.BeginInvoke(new Action(() => OnEvents(batch)));
        _monitor.StateChanged += (state, reason) => Dispatcher.BeginInvoke(new Action(() => OnState(state, reason)));
        _tray.ShowRequested += () => Dispatcher.BeginInvoke(new Action(ShowFromTray));
        _tray.QuitRequested += () => Dispatcher.BeginInvoke(new Action(Quit));

        Theme.Listen();
        Theme.SetMode(_settings.Appearance);
        Theme.Changed += OnThemeChanged;
        _clock.Tick += (_, _) => OnClock();
        _clock.Start();

        Application.Current.SessionEnding += (_, _) => _quitting = true;
        Activated += (_, _) => { _unread = 0; _tray.SetUnread(0); };
        Closing += OnClosing;
        Closed += OnClosed;

        // The folder is the first argument (as in the original), else the one watched last time.
        var start = args.Length > 0 ? args[0] : _settings.LastFolder;
        _ready = true;
        UpdateAll();
        if (!string.IsNullOrWhiteSpace(start))
            Loaded += (_, _) => StartWatching(start!);
    }

    private static string VersionText() =>
        System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    // MARK: Choosing the folder

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Choose Folder"), InitialDirectory = _root ?? "" };
        if (dialog.ShowDialog(this) == true) StartWatching(dialog.FolderName);
    }

    private void PathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            StartWatching(PathBox.Text);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            PathBox.Text = _root ?? "";
            e.Handled = true;
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } items) return;
        var path = items[0];
        StartWatching(Directory.Exists(path) ? path : EventPaths.FolderOf(path));
    }

    private void StartWatching(string folder)
    {
        folder = folder.Trim().Trim('"');
        if (folder.Length == 0) return;
        if (folder.Length == 2 && folder[1] == ':') folder += "\\";     // "D:" is the current folder on D:, "D:\" is the disk

        var different = !string.Equals(folder.TrimEnd('\\'), (_root ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        _root = folder;
        PathBox.Text = folder;
        _settings.Remember(folder);
        if (!_settings.HasSettings(folder)) _settings.Save(folder, _settings.For(folder));
        _folderSettings = _settings.For(folder);
        _rules = new ExcludeRules(_folderSettings.ExcludeList);

        if (different) ClearLog();
        _stats = new ActivityStats(folder, DateTime.Now);
        _since = DateTime.Now;
        _alerts = new AlertEngine();
        _unread = 0;
        _tray.SetUnread(0);
        RestartFileLogger();

        if (_rules.CoversRoot(folder))
            AddNotice(Loc.T("These rules cover the whole watched folder, so nothing is reported."));
        _monitor.Start(folder, _rules, new PollOptions(_settings.PollSeconds, _settings.FullScanMinutes, _settings.LiveNetwork));
        _settings.Save();
        UpdateAll();
    }

    // MARK: Events from the monitor (UI thread)

    private void OnState(MonitorState state, string? reason)
    {
        _state = state;
        _problem = reason;
        Leds.Monitoring = state == MonitorState.Watching;
        UpdateStatus();
        UpdateInspector();
    }

    private void OnEvents(IReadOnlyList<ChangeEvent> events)
    {
        if (_root == null || events.Count == 0) return;
        var now = DateTime.Now;

        _stats?.Record(events, now);
        _fileLogger?.Append(events.Where(e => e.Kind != ChangeKind.Info).ToList());
        Leds.Flash(events.Select(e => e.Kind).ToList());
        foreach (var e in events)
            if (e.Kind != ChangeKind.Info) _lastEvents[e.Kind] = e;

        // Burst or single lines. A burst that goes on from the previous batch stays one line.
        var entries = _settings.CombineBursts
            ? EventDigest.Group(events)
            : events.Select(e => new DigestEntry(e)).ToList();
        var added = new List<LogLine>();
        foreach (var entry in entries)
        {
            if (entry.Burst != null)
            {
                var previous = added.Count == 0 && _lines.Count > 0 ? _lines[^1] : null;
                if (previous?.Burst != null && previous.Burst.CanMerge(entry.Burst))
                {
                    previous.Burst.Merge(entry.Burst);
                    _log.Update(previous);
                    continue;
                }
                added.Add(new LogLine(entry.Burst));
            }
            else
            {
                added.Add(new LogLine(entry.Single!));
            }
        }
        _lines.AddRange(added);
        var shown = added.Where(Shown).ToList();
        if (shown.Count > 0) _log.AppendRange(shown);
        TrimLog();

        // The list of deleted files has every deleted item, also those a burst combined.
        var gone = events.Where(e => e.Kind == ChangeKind.Deleted).TakeLast(_settings.MaxLines).Select(e => new LogLine(e)).ToList();
        if (gone.Count > 0)
        {
            _deletedLines.AddRange(gone);
            _deleted.AppendRange(gone);
            var excess = _deletedLines.Count - _settings.MaxLines;
            if (excess > 0)
            {
                for (var i = 0; i < excess; i++) _deleted.Remove(_deletedLines[i]);
                _deletedLines.RemoveRange(0, excess);
            }
        }

        foreach (var alert in _alerts.Process(events, _folderSettings.Alerts, now)) Notify(alert);

        if (!IsActive || !IsVisible || WindowState == WindowState.Minimized)
        {
            _unread += events.Count(e => e.Kind != ChangeKind.Info);
            _tray.SetUnread(_unread);
        }

        UpdateLast();
        UpdateFill();
    }

    private bool Shown(LogLine line) =>
        line.IsBurst ? _filter.Matches(line.Burst!) : _filter.Matches(line.Event!);

    /// <summary>Drops the oldest lines when there are more than the limit, and says so.</summary>
    private void TrimLog()
    {
        var excess = _lines.Count - _settings.MaxLines;
        if (excess <= 0) return;
        if (excess > 200)
        {
            _lines.RemoveRange(0, excess);
            _log.Rebuild(_lines.Where(Shown));
        }
        else
        {
            for (var i = 0; i < excess; i++) _log.Remove(_lines[i]);
            _lines.RemoveRange(0, excess);
        }
        _truncated = true;
        UpdateBanner();
    }

    private void AddNotice(string text)
    {
        var line = new LogLine(ChangeEvent.Notice(text));
        _lines.Add(line);
        _log.Append(line);
        TrimLog();
        UpdateFill();
    }

    private void Expand(LogLine line)
    {
        if (line.Burst is not { } burst) return;
        var at = _lines.IndexOf(line);
        if (at < 0) return;
        var members = burst.Events.Select(e => new LogLine(e)).ToList();
        if (burst.Count > burst.Events.Count)
            members.Add(new LogLine(ChangeEvent.Notice(Loc.F("… and {0} more are not listed here; they are in the totals and, if it is on, the log file",
                (burst.Count - burst.Events.Count).ToString("N0")))));
        _lines.RemoveAt(at);
        _lines.InsertRange(at, members);
        _log.Replace(line, members.Where(Shown));
        TrimLog();
        UpdateFill();
    }

    private void Notify(FiredAlert alert)
    {
        var name = _root == null ? "" : EventPaths.NameOf(_root);
        var kind = Loc.Kind(alert.First.Kind);
        var title = (alert.Count > 1 ? kind + " ×" + alert.Count : kind) + (name.Length > 0 ? " – " + name : "");
        var text = alert.Count > 1
            ? Loc.F("{0} events, the last: {1}", alert.Count, alert.Last.Path)
            : alert.First.Path;
        _tray.Notify(title, text, alert.First.Kind == ChangeKind.Deleted);
    }

    // MARK: Log to file

    private void RestartFileLogger()
    {
        _fileLogger?.Dispose();
        _fileLogger = null;
        _logStatus = null;
        _logFailed = false;
        if (!_settings.LogToFile || string.IsNullOrEmpty(_settings.LogFolder) || _root == null) return;
        var name = EventPaths.NameOf(_root);
        FileLogger? logger = null;
        logger = new FileLogger(_settings.LogFolder, name.Length > 0 ? name : "root", _settings.LogFormat, (error, count) =>
        {
            var file = logger?.CurrentFileName ?? "";
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _logFailed = error != null;
                _logStatus = error != null
                    ? Loc.F("Cannot write: {0}", error)
                    : Loc.F("Writing to “{0}”: {1} events so far.", file, count.ToString("N0"));
                UpdateInspector();
            }));
        });
        _fileLogger = logger;
    }

    // MARK: Filter, save, clear

    private void ApplyFilter()
    {
        if (!_ready) return;
        _log.Rebuild(_lines.Where(Shown));
        UpdateFilterButton();
        UpdateFill();
    }

    private void FilterButton_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        FilterBar.Visibility = FilterButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (FilterButton.IsChecked == true) SearchBox.Focus();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        _filter.Text = SearchBox.Text;
        ApplyFilter();
    }

    private void Kind_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var kinds = new HashSet<ChangeKind>();
        if (KindChanged.IsChecked == true) kinds.Add(ChangeKind.Changed);
        if (KindAdded.IsChecked == true) kinds.Add(ChangeKind.Added);
        if (KindDeleted.IsChecked == true) kinds.Add(ChangeKind.Deleted);
        if (KindRenamed.IsChecked == true) kinds.Add(ChangeKind.Renamed);
        _filter.Kinds = kinds;
        ApplyFilter();
    }

    private void ResetFilter_Click(object sender, RoutedEventArgs e)
    {
        _ready = false;   // one rebuild, not one per box
        SearchBox.Text = "";
        KindChanged.IsChecked = KindAdded.IsChecked = KindDeleted.IsChecked = KindRenamed.IsChecked = true;
        _filter.Text = "";
        _filter.Kinds = new HashSet<ChangeKind>(ChangeKindExtensions.Counted);
        _ready = true;
        ApplyFilter();
    }

    private void UpdateFilterButton() =>
        FilterButton.Content = _filter.IsActive ? Loc.T("Filter") + " ●" : Loc.T("Filter");

    private List<ChangeEvent> ExportEvents() =>
        _lines.Where(Shown)
              .SelectMany(l => l.IsBurst ? l.Burst!.Events : new List<ChangeEvent> { l.Event! })
              .Where(e => e.Kind != ChangeKind.Info)
              .ToList();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var events = ExportEvents();
        if (events.Count == 0) return;
        var name = _root == null ? "log" : EventPaths.NameOf(_root);
        var dialog = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv|" + Loc.T("Text") + " (*.log)|*.log",
            FileName = FileLogger.NamePrefix + name + " " + DateTime.Now.ToString("yyyy-MM-dd"),
            DefaultExt = ".csv",
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        var format = string.Equals(Path.GetExtension(dialog.FileName), ".csv", StringComparison.OrdinalIgnoreCase)
            ? LogFileFormat.Csv : LogFileFormat.Text;
        try
        {
            File.WriteAllText(dialog.FileName, EventLogFormatter.Document(events, format), new UTF8Encoding(true));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Loc.T("The log could not be saved"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        ClearLog();
        UpdateFill();
    }

    private void ClearLog()
    {
        _lines.Clear();
        _deletedLines.Clear();
        _log.Clear();
        _deleted.Clear();
        _lastEvents.Clear();
        UpdateLast();
        _truncated = false;
        UpdateBanner();
    }

    private void Latest_Click(object sender, RoutedEventArgs e) => _log.JumpToLatest();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (!control) return;
        if (e.Key == Key.S && !shift) { Save_Click(this, new RoutedEventArgs()); e.Handled = true; }
        else if (e.Key == Key.K && !shift) { Clear_Click(this, new RoutedEventArgs()); e.Handled = true; }
        else if (e.Key == Key.F && shift) { FilterButton.IsChecked = FilterButton.IsChecked != true; e.Handled = true; }
    }

    // MARK: Options menu

    private static MenuItem Item(string header, Action action, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    private static MenuItem Check(string header, bool isChecked, Action<bool> action)
    {
        var item = new MenuItem { Header = header, IsCheckable = true, IsChecked = isChecked };
        item.Click += (_, _) => action(item.IsChecked);
        return item;
    }

    private void Options_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = OptionsButton, Placement = PlacementMode.Bottom };
        var hasFolder = _root != null;

        menu.Items.Add(Item(Loc.T("Choose Folder…"), () => Choose_Click(this, new RoutedEventArgs())));
        if (_settings.RecentFolders.Count > 0)
        {
            var recent = new MenuItem { Header = Loc.T("Recent addresses") };
            foreach (var folder in _settings.RecentFolders.ToList())
            {
                var item = new MenuItem { Header = new TextBlock { Text = folder } };
                item.Click += (_, _) => StartWatching(folder);
                recent.Items.Add(item);
            }
            menu.Items.Add(recent);
        }
        menu.Items.Add(Item(Loc.T("Show Folder in Explorer"), () => OpenInExplorer(_root!), hasFolder));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Loc.T("Exclude List…"), () => OpenSettings(0), hasFolder));
        menu.Items.Add(Item(Loc.T("Alerts…"), () => OpenSettings(1), hasFolder));
        menu.Items.Add(Item(Loc.T("Log to File…"), () => OpenSettings(2)));
        menu.Items.Add(new Separator());

        var lines = new MenuItem { Header = Loc.T("Lines in the log") };
        foreach (var limit in new[] { 500, 1000, 2500, 5000 })
        {
            var captured = limit;
            lines.Items.Add(Check(Loc.F("{0} lines", limit.ToString("N0")), _settings.MaxLines == limit, _ => SetMaxLines(captured)));
        }
        menu.Items.Add(lines);

        menu.Items.Add(Check(Loc.T("Live events for network folders"), _settings.LiveNetwork, on =>
        {
            _settings.LiveNetwork = on;
            _settings.Save();
            // Watch the current folder again with the other method; the log stays.
            if (_root != null && FolderMonitor.IsNetworkPath(_root)) StartWatching(_root);
        }));
        var full = new MenuItem
        {
            Header = _settings.FullScanMinutes == 0
                ? Loc.T("Quick checks of big shares: off")
                : Loc.F("Full scan of big shares every {0} min", _settings.FullScanMinutes),
        };
        foreach (var minutes in new[] { 0, 1, 5, 15, 30 })
        {
            var captured = minutes;
            full.Items.Add(Check(minutes == 0 ? Loc.T("Quick checks off") : Loc.F("{0} minutes", minutes),
                _settings.FullScanMinutes == minutes, _ => SetPolling(_settings.PollSeconds, captured)));
        }
        menu.Items.Add(full);

        var poll = new MenuItem { Header = Loc.F("Check network folders every {0} s", _settings.PollSeconds) };
        foreach (var seconds in new[] { 2, 5, 10, 30, 60 })
        {
            var captured = seconds;
            poll.Items.Add(Check(Loc.F("{0} seconds", seconds), _settings.PollSeconds == seconds,
                _ => SetPolling(captured, _settings.FullScanMinutes)));
        }
        menu.Items.Add(poll);
        var look = new MenuItem { Header = Loc.T("Appearance") };
        foreach (var (mode, label) in new[] { ("System", "Follow Windows"), ("Light", "Light"), ("Dark", "Dark") })
        {
            var captured = mode;
            look.Items.Add(Check(Loc.T(label), _settings.Appearance == mode, _ =>
            {
                _settings.Look = captured;
                _settings.Save();
                Theme.SetMode(captured);
            }));
        }
        menu.Items.Add(look);
        menu.Items.Add(Check(Loc.T("Combine bursts into one line"), _settings.CombineBursts, on =>
        {
            _settings.CombineBursts = on;
            _settings.Save();
        }));
        menu.Items.Add(Check(Loc.T("Keep monitoring in the notification area when the window is closed"), _settings.KeepRunning, on =>
        {
            _settings.KeepRunning = on;
            _settings.Save();
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Loc.T("Quit MonitorFolder"), Quit));
        menu.IsOpen = true;
    }

    private void SetPolling(int seconds, int fullScanMinutes)
    {
        _settings.PollSeconds = seconds;
        _settings.FullScanMinutes = fullScanMinutes;
        _settings.Save();
        _monitor.ApplyPollOptions(new PollOptions(seconds, fullScanMinutes, _settings.LiveNetwork));
        UpdateStatus();
    }

    private void SetMaxLines(int limit)
    {
        _settings.MaxLines = limit;
        _settings.Save();
        _truncated = false;
        TrimLog();
        UpdateBanner();
        UpdateFill();
    }

    private void OpenSettings(int tab)
    {
        var working = _root != null ? _settings.For(_root).Copy() : new FolderSettings();
        var window = new FolderSettingsWindow(_settings, _root, working, _logStatus, tab) { Owner = this };
        if (window.ShowDialog() != true) return;

        if (_root != null)
        {
            _folderSettings = window.Result;
            _settings.Save(_root, _folderSettings);
            ApplyRules();
        }
        RestartFileLogger();
        _settings.Save();
        UpdateAll();
    }

    private void ApplyRules()
    {
        var rules = new ExcludeRules(_folderSettings.ExcludeList);
        var changed = !rules.Rules.SequenceEqual(_rules.Rules);
        _rules = rules;
        _monitor.SetRules(rules);
        if (changed && _root != null && rules.CoversRoot(_root))
            AddNotice(Loc.T("These rules cover the whole watched folder, so nothing is reported."));
    }

    private void AddExcludeRule(string rule)
    {
        if (_root == null) return;
        if (!_folderSettings.ExcludeList.Contains(rule, StringComparer.OrdinalIgnoreCase))
            _folderSettings.ExcludeList.Add(rule);
        _settings.Save(_root, _folderSettings);
        _settings.Save();
        ApplyRules();
        AddNotice(Loc.T("Excluded") + ": " + rule);
        UpdateInspector();
    }

    private void Details_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowDetails = DetailsButton.IsChecked == true;
        _settings.Save();
        ApplyDetailsVisibility();
        UpdateInspector();
    }

    private void ApplyDetailsVisibility()
    {
        var show = _settings.ShowDetails;
        InspectorScroll.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Splitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SplitterColumn.Width = show ? GridLength.Auto : new GridLength(0);
        InspectorColumn.MinWidth = show ? 220 : 0;
        InspectorColumn.Width = show ? new GridLength(300) : new GridLength(0);
    }

    // MARK: Right-click on a log line

    private void LogBox_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = LogBox.ContextMenu ?? new ContextMenu();
        LogBox.ContextMenu = menu;
        menu.Items.Clear();

        menu.Items.Add(new MenuItem { Command = ApplicationCommands.Copy, CommandTarget = LogBox });

        var pointer = LogBox.GetPositionFromPoint(Mouse.GetPosition(LogBox), true);
        var line = pointer?.Paragraph?.Tag as LogLine;
        if (line != null && line.Kind != ChangeKind.Info && _root != null)
        {
            string path, folder;
            bool isFolder;
            if (line.Burst is { } burst)
            {
                path = burst.Folder;
                folder = burst.Folder;
                isFolder = true;
            }
            else
            {
                var ev = line.Event!;
                path = ev.Path;
                isFolder = ev.IsDirectory;
                folder = ev.IsDirectory ? ev.Path : ev.Folder;
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(Item(Loc.T("Copy Path"), () => CopyText(path)));
            menu.Items.Add(Item(Loc.T("Show in Explorer"), () => ShowInExplorer(path)));

            var root = _root.TrimEnd('\\', '/');
            var inside = folder.Length > root.Length && folder.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
            menu.Items.Add(new Separator());
            if (inside)
            {
                var name = EventPaths.NameOf(folder);
                menu.Items.Add(Item(Loc.F("Exclude Folder “{0}”", name), () => AddExcludeRule(@".\" + folder.Substring(root.Length + 1))));
            }
            if (line.Event != null)
            {
                var name = line.Event.Name;
                if (name.Length > 0)
                {
                    menu.Items.Add(Item(Loc.F(isFolder ? "Exclude Folders Named “{0}”" : "Exclude Files Named “{0}”", name), () => AddExcludeRule(name)));
                    var dot = name.LastIndexOf('.');
                    if (!isFolder && dot > 0 && dot < name.Length - 1)
                    {
                        var ext = name.Substring(dot + 1);
                        menu.Items.Add(Item(Loc.F("Exclude “*.{0}” Files", ext), () => AddExcludeRule("*." + ext)));
                    }
                }
            }
        }
        menu.Items.Add(new MenuItem { Command = ApplicationCommands.SelectAll, CommandTarget = LogBox });
    }

    private static void CopyText(string text)
    {
        try { Clipboard.SetText(text); }
        catch { /* the clipboard is busy: the user can try again */ }
    }

    private static void ShowInExplorer(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
                return;
            }
            var folder = EventPaths.FolderOf(path);
            if (Directory.Exists(folder)) OpenInExplorer(folder);
        }
        catch { /* nothing sensible to do */ }
    }

    private static void OpenInExplorer(string folder)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true }); }
        catch { /* nothing sensible to do */ }
    }

    // MARK: Updating the screen

    private void UpdateAll()
    {
        UpdateStatus();
        UpdateInspector();
        UpdateLast();
        UpdateFill();
        UpdateBanner();
        UpdateFilterButton();
    }

    private void UpdateStatus()
    {
        if (_root == null)
        {
            StatusText.Text = Loc.T("Monitored path : (none, choose a folder)");
            return;
        }
        var parts = new List<string>();
        switch (_state)
        {
            case MonitorState.Watching: parts.Add(WatchingText()); break;
            case MonitorState.Starting: parts.Add(StartingText()); break;
            default: parts.Add(Loc.T("folder not available")); break;
        }
        if (_state == MonitorState.Watching && _since != null)
            parts.Add(Loc.T("Watching for") + " " + Duration(DateTime.Now - _since.Value));
        if (_rules.Rules.Count > 0)
            parts.Add(_rules.Rules.Count == 1 ? Loc.T("1 exclusion") : Loc.F("{0} exclusions", _rules.Rules.Count));
        if (_settings.LogToFile && _fileLogger != null)
            parts.Add(_logFailed ? Loc.T("log file problem") : Loc.T("logging to file"));
        StatusText.Text = string.Join("  ·  ", parts);
    }

    private string WatchingText()
    {
        if (!_monitor.IsPolling) return Loc.T("live events");
        var poll = _monitor.PollStatus;
        if (poll != null && poll.Quick)
            return Loc.F("network folder, quick checks every {0} s, full scan every {1} min",
                (int)poll.Interval.TotalSeconds, (int)poll.FullScanEvery.TotalMinutes);
        return Loc.F("network folder, checked every {0} s", _settings.PollSeconds);
    }

    private string StartingText()
    {
        var poll = _monitor.PollStatus;
        if (_monitor.IsPolling && poll is { Scanning: true })
            return Loc.F("scanning… {0} items so far, {1}", poll.Items.ToString("N0"), Duration(poll.ScanElapsed));
        return Loc.T("starting…");
    }

    private static string Duration(TimeSpan span)
    {
        if (span.TotalMinutes < 1) return Loc.F("{0} seconds", (int)span.TotalSeconds);
        if (span.TotalHours < 1) return Loc.F("{0} minutes", (int)span.TotalMinutes);
        if (span.TotalDays < 1) return Loc.F("{0} h {1} min", (int)span.TotalHours, span.Minutes);
        return Loc.F("{0} d {1} h", (int)span.TotalDays, span.Hours);
    }

    private void UpdateInspector()
    {
        if (!_settings.ShowDetails || !_ready) return;
        var logText = _settings.LogToFile && _fileLogger != null ? _logStatus ?? Loc.T("starting…") : null;
        Inspector.Update(_stats, new InspectorState(_state, _problem, _root, _rules.Rules.Count, logText, _since), DateTime.Now);
    }

    private void UpdateLast()
    {
        SetLast(LastChanged, ChangeKind.Changed);
        SetLast(LastAdded, ChangeKind.Added);
        SetLast(LastDeleted, ChangeKind.Deleted);
        SetLast(LastRenamed, ChangeKind.Renamed);
    }

    private void SetLast(TextBlock label, ChangeKind kind)
    {
        label.Text = _lastEvents.TryGetValue(kind, out var e) ? LineText.Of(e) : Loc.Kind(kind) + ":";
        var brush = Theme.TextBrush(kind);
        if (brush != null) label.Foreground = brush; else label.ClearValue(TextBlock.ForegroundProperty);
    }

    private void UpdateFill()
    {
        FillBar.Value = Math.Min(1, (double)_lines.Count / Math.Max(1, _settings.MaxLines));
        ClearButton.IsEnabled = _lines.Count > 0 || _deletedLines.Count > 0 || _lastEvents.Count > 0;
        SaveButton.IsEnabled = _lines.Any(Shown);
    }

    private void UpdateBanner()
    {
        TooManyLines.Visibility = _truncated ? Visibility.Visible : Visibility.Collapsed;
        TooManyLines.Text = Loc.F("Too many lines. Last {0} shown.", _settings.MaxLines.ToString("N0"));
    }

    private void OnThemeChanged()
    {
        _log.RefreshColors();
        _deleted.RefreshColors();
        UpdateLast();
        UpdateInspector();
    }

    private void OnClock()
    {
        foreach (var alert in _alerts.Due(_folderSettings.Alerts, DateTime.Now)) Notify(alert);
        if (IsVisible && WindowState != WindowState.Minimized)
        {
            UpdateStatus();
            UpdateInspector();
        }
    }

    // MARK: Window, tray and closing

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        _unread = 0;
        _tray.SetUnread(0);
    }

    private void Quit()
    {
        _quitting = true;
        Close();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_quitting && _settings.KeepRunning)
        {
            // Keep watching: only the window goes away, the icon in the notification area stays.
            e.Cancel = true;
            Hide();
            return;
        }
        SavePlacement();
        _settings.Save();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _clock.Stop();
        _monitor.Dispose();
        _fileLogger?.Dispose();
        _tray.Dispose();
    }

    private void RestorePlacement()
    {
        if (_settings.WindowLeft is double left && _settings.WindowTop is double top
            && _settings.WindowWidth is double width && _settings.WindowHeight is double height)
        {
            var screenLeft = SystemParameters.VirtualScreenLeft;
            var screenTop = SystemParameters.VirtualScreenTop;
            var onScreen = left < screenLeft + SystemParameters.VirtualScreenWidth - 80
                           && top < screenTop + SystemParameters.VirtualScreenHeight - 80
                           && left + width > screenLeft + 80
                           && top + height > screenTop + 80;
            if (onScreen && width >= MinWidth && height >= MinHeight)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = left;
                Top = top;
                Width = width;
                Height = height;
            }
        }
        if (_settings.Maximized) WindowState = WindowState.Maximized;
    }

    private void SavePlacement()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (bounds.Width > 0 && bounds.Height > 0)
        {
            _settings.WindowLeft = bounds.Left;
            _settings.WindowTop = bounds.Top;
            _settings.WindowWidth = bounds.Width;
            _settings.WindowHeight = bounds.Height;
        }
        _settings.Maximized = WindowState == WindowState.Maximized;
    }
}
