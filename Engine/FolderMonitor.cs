using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MonitorFolder.Engine;

public enum MonitorState
{
    /// <summary>Opening the folder.</summary>
    Starting,
    /// <summary>Windows tells us about changes as they happen.</summary>
    Watching,
    /// <summary>The folder cannot be read (share gone, disk removed, no access). We keep trying.</summary>
    Unavailable,
}

/// <summary>
/// Watches one folder and everything below it with System.IO.FileSystemWatcher, like the original.
///
/// Windows reports changes on network shares too, also those made by other computers, so unlike
/// the Mac version there is no polling here. What this class adds to the plain watcher:
///
/// * The watcher's own event handlers only put the raw event in a queue. The expensive things
///   (is it a folder? is it excluded?) happen on another thread every 150 ms, so a slow share can
///   never make the watcher's small buffer overflow because we were busy.
/// * One write makes Windows raise several Changed events: the same path is reported at most
///   once per 2 seconds. A change of a folder's own time (follows from every add and delete in
///   it) is not reported.
/// * Events are handed on in batches, so the screen is updated a few times a second at most.
/// * A buffer overflow is reported, and when the folder disappears the monitor keeps trying to
///   get it back and says when it has.
/// </summary>
public sealed class FolderMonitor : IDisposable
{
    /// <summary>A batch of events. Raised on a background thread.</summary>
    public event Action<IReadOnlyList<ChangeEvent>>? EventsReady;

    /// <summary>The state changed. Raised on a background thread. The text is the reason, when there is one.</summary>
    public event Action<MonitorState, string?>? StateChanged;

    private enum RawKind { Changed, Created, Deleted, Renamed }
    private sealed record Raw(RawKind Kind, string Path, string? OldPath, DateTime Date);

    private const int BufferSize = 64 * 1024;           // the most Windows allows over a network
    private static readonly TimeSpan FlushEvery = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ChangedWindow = TimeSpan.FromSeconds(2);

    private readonly ConcurrentQueue<Raw> _raw = new();
    private readonly object _gate = new();               // guards the fields below
    private readonly Dictionary<string, DateTime> _lastChanged = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _knownFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ChangeEvent> _notices = new();

    private FileSystemWatcher? _watcher;
    private NetworkPoller? _poller;
    private Timer? _flushTimer;
    private Timer? _retryTimer;
    private ExcludeRules _rules = ExcludeRules.Empty;
    private string _root = "";
    private int _generation;
    private bool _disposed;
    private MonitorState _state = MonitorState.Starting;

    /// <summary>How often a network folder is scanned. Set before <see cref="Start"/>, or use <see cref="ApplyPollOptions"/>.</summary>
    public PollOptions Poll { get; private set; } = new(5, 5);

    /// <summary>True when the folder is a network folder and is watched by scanning it.</summary>
    public bool IsPolling => _poller != null;

    /// <summary>What the scanning is doing; null when not scanning.</summary>
    public PollStatus? PollStatus { get; private set; }

    public string Root => _root;
    public MonitorState State => _state;

    /// <summary>Starts watching a folder, or restarts with other rules. Returns at once; the state follows.</summary>
    public void Start(string folder, ExcludeRules rules, PollOptions? poll = null)
    {
        Stop();
        int generation;
        lock (_gate)
        {
            if (_disposed) return;
            _root = TrimTrailingSeparator(folder);
            _rules = rules;
            if (poll != null) Poll = poll;
            PollStatus = null;
            generation = ++_generation;
            _lastChanged.Clear();
            _knownFolders.Clear();
            _notices.Clear();
            while (_raw.TryDequeue(out _)) { }
        }
        SetState(MonitorState.Starting, null);
        // Opening a share that does not answer can take a long time: not on the caller's thread.
        Task.Run(() => Open(generation, announceReturn: false));
    }

    /// <summary>Only the exclude rules changed: no need to open the folder again.</summary>
    public void SetRules(ExcludeRules rules)
    {
        lock (_gate)
        {
            _rules = rules;
            // A scan takes a new baseline with the new rules.
            if (_poller != null) StartPoller(_generation);
        }
    }

    /// <summary>The scan intervals changed: a network folder is scanned again from a new baseline.</summary>
    public void ApplyPollOptions(PollOptions poll)
    {
        lock (_gate)
        {
            if (Poll == poll) return;
            Poll = poll;
            if (_poller != null) StartPoller(_generation);
        }
    }

    /// <summary>A network folder (\server\share or a mapped network drive) is scanned: the file server does
    /// not always announce changes made by other computers. Call with <c>_gate</c> held.</summary>
    private void StartPoller(int generation)
    {
        _poller?.Stop();
        PollStatus = null;
        var poller = new NetworkPoller(_root, Poll, _rules,
            events => PollEvents(generation, events),
            (state, reason, status) =>
            {
                lock (_gate)
                {
                    if (generation != _generation || _disposed) return;
                    PollStatus = status;
                }
                SetState(state, reason);
            });
        _poller = poller;
        poller.Start();
    }

    private void PollEvents(int generation, IReadOnlyList<ChangeEvent> events)
    {
        lock (_gate)
        {
            if (generation != _generation || _disposed) return;
        }
        var shown = events.Where(e => e.Kind == ChangeKind.Info || !IsOwnLogFile(e.Path)).ToList();
        if (shown.Count == 0) return;
        try { EventsReady?.Invoke(shown); }
        catch { /* a failing listener must not stop the scanning */ }
    }

    public static bool IsNetworkPath(string folder)
    {
        try
        {
            if (folder.StartsWith(@"\\") && !folder.StartsWith(@"\\?\") && !folder.StartsWith(@"\\.\")) return true;
            var root = Path.GetPathRoot(folder);
            return !string.IsNullOrEmpty(root) && root.Length >= 2 && root[1] == ':'
                   && new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch { return false; }
    }

    public void Stop()
    {
        FileSystemWatcher? watcher;
        Timer? flush, retry;
        NetworkPoller? poller;
        lock (_gate)
        {
            _generation++;
            poller = _poller; _poller = null;
            watcher = _watcher; _watcher = null;
            flush = _flushTimer; _flushTimer = null;
            retry = _retryTimer; _retryTimer = null;
        }
        if (watcher != null)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
        flush?.Dispose();
        retry?.Dispose();
        poller?.Stop();
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        Stop();
    }

    // MARK: Opening

    private void Open(int generation, bool announceReturn)
    {
        string root;
        lock (_gate)
        {
            if (generation != _generation || _disposed) return;
            root = _root;
        }

        if (!Poll.LiveNetwork && IsNetworkPath(root))
        {
            lock (_gate)
            {
                if (generation != _generation || _disposed) return;
                StartPoller(generation);
            }
            return;
        }

        FileSystemWatcher watcher;
        try
        {
            if (!Directory.Exists(root))
                throw new DirectoryNotFoundException(Loc.T("Cannot read this folder. For a network share: is it still connected?"));
            watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                InternalBufferSize = BufferSize,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                             | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
            };
            watcher.Changed += (_, e) => Enqueue(RawKind.Changed, e.FullPath, null);
            watcher.Created += (_, e) => Enqueue(RawKind.Created, e.FullPath, null);
            watcher.Deleted += (_, e) => Enqueue(RawKind.Deleted, e.FullPath, null);
            watcher.Renamed += (_, e) => Enqueue(RawKind.Renamed, e.FullPath, e.OldFullPath);
            watcher.Error += (_, e) => OnError(generation, e.GetException());
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            GoUnavailable(generation, ex.Message);
            return;
        }

        lock (_gate)
        {
            // Gone stale while opening, or a slower retry of ours got there first.
            if (generation != _generation || _disposed || _watcher != null)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
                return;
            }
            _watcher = watcher;
            _retryTimer?.Dispose();
            _retryTimer = null;
            _flushTimer?.Dispose();
            _flushTimer = new Timer(_ => Flush(generation), null, FlushEvery, Timeout.InfiniteTimeSpan);
            if (announceReturn) _notices.Add(ChangeEvent.Notice(Loc.T("Folder is available again")));
        }
        SetState(MonitorState.Watching, null);
    }

    private void OnError(int generation, Exception error)
    {
        lock (_gate)
        {
            if (generation != _generation || _disposed) return;
        }
        if (error is InternalBufferOverflowException)
        {
            // Not fatal: the watcher carries on. Say that something may be missing.
            lock (_gate) _notices.Add(ChangeEvent.Notice(Loc.T("The system dropped some events; recent changes may be missing")));
            return;
        }
        // The folder or the share is gone (or access was taken away).
        FileSystemWatcher? old;
        lock (_gate) { old = _watcher; _watcher = null; }
        if (old != null)
        {
            old.EnableRaisingEvents = false;
            old.Dispose();
        }
        GoUnavailable(generation, error.Message);
    }

    private void GoUnavailable(int generation, string reason)
    {
        lock (_gate)
        {
            if (generation != _generation || _disposed) return;
            var wasAvailable = _state != MonitorState.Unavailable;
            if (wasAvailable) _notices.Add(ChangeEvent.Notice(Loc.T("Folder is not available") + ": " + reason));
            _retryTimer?.Dispose();
            _retryTimer = new Timer(_ => Open(generation, announceReturn: true), null, RetryEvery, RetryEvery);
            // The flush timer keeps running while we wait, so the notice above reaches the screen.
            _flushTimer ??= new Timer(_ => Flush(generation), null, FlushEvery, Timeout.InfiniteTimeSpan);
        }
        SetState(MonitorState.Unavailable, reason);
    }

    private void SetState(MonitorState state, string? reason)
    {
        _state = state;
        StateChanged?.Invoke(state, reason);
    }

    // MARK: Events

    private void Enqueue(RawKind kind, string path, string? oldPath) =>
        _raw.Enqueue(new Raw(kind, path, oldPath, DateTime.Now));

    private void Flush(int generation)
    {
        List<ChangeEvent> batch = new();
        ExcludeRules rules;
        string root;
        lock (_gate)
        {
            if (generation != _generation || _disposed) return;
            rules = _rules;
            root = _root;
            batch.AddRange(_notices);
            _notices.Clear();
        }

        // At most this many per round, so one huge copy cannot keep the screen waiting.
        for (var taken = 0; taken < 20_000 && _raw.TryDequeue(out var raw); taken++)
            Translate(raw, rules, root, batch);

        if (batch.Count > 0)
        {
            try { EventsReady?.Invoke(batch); }
            catch { /* a failing listener must not stop the watcher */ }
        }

        lock (_gate)
        {
            if (generation != _generation || _disposed) return;
            _flushTimer?.Change(FlushEvery, Timeout.InfiniteTimeSpan);
        }
    }

    private void Translate(Raw raw, ExcludeRules rules, string root, List<ChangeEvent> into)
    {
        if (IsOwnLogFile(raw.Path)) return;

        switch (raw.Kind)
        {
            case RawKind.Renamed:
            {
                var old = raw.OldPath ?? "";
                var oldOut = rules.Excludes(old, root);
                var newOut = rules.Excludes(raw.Path, root);
                if (oldOut && newOut) return;
                var folder = IsFolder(raw.Path);
                if (oldOut) { Remember(raw.Path, folder); into.Add(new(ChangeKind.Added, raw.Path, null, raw.Date, folder)); }
                else if (newOut) into.Add(new(ChangeKind.Deleted, old, null, raw.Date, WasFolder(old)));
                else
                {
                    Forget(old);
                    Remember(raw.Path, folder);
                    into.Add(new(ChangeKind.Renamed, raw.Path, old, raw.Date, folder));
                }
                break;
            }

            case RawKind.Created:
            {
                if (rules.Excludes(raw.Path, root)) return;
                var folder = IsFolder(raw.Path);
                Remember(raw.Path, folder);
                into.Add(new(ChangeKind.Added, raw.Path, null, raw.Date, folder));
                break;
            }

            case RawKind.Deleted:
            {
                if (rules.Excludes(raw.Path, root)) return;
                var wasFolder = WasFolder(raw.Path);
                Forget(raw.Path);
                into.Add(new(ChangeKind.Deleted, raw.Path, null, raw.Date, wasFolder));
                break;
            }

            default:   // Changed
            {
                if (rules.Excludes(raw.Path, root)) return;
                lock (_gate)
                {
                    if (_lastChanged.TryGetValue(raw.Path, out var last) && raw.Date - last < ChangedWindow) return;
                    if (_lastChanged.Count > 50_000) _lastChanged.Clear();
                    _lastChanged[raw.Path] = raw.Date;
                }
                // A folder's own time changes with everything that happens in it: not news.
                if (IsFolder(raw.Path)) return;
                into.Add(new(ChangeKind.Changed, raw.Path, null, raw.Date, false));
                break;
            }
        }
    }

    private static bool IsFolder(string path)
    {
        try { return Directory.Exists(path); }
        catch { return false; }
    }

    // A deleted item cannot be asked what it was: remember the folders we have seen.
    private void Remember(string path, bool folder)
    {
        if (!folder) return;
        lock (_gate)
        {
            if (_knownFolders.Count > 100_000) _knownFolders.Clear();
            _knownFolders.Add(path);
        }
    }

    private void Forget(string path)
    {
        lock (_gate) _knownFolders.Remove(path);
    }

    private bool WasFolder(string path)
    {
        lock (_gate) return _knownFolders.Contains(path);
    }

    /// <summary>The files the app writes itself (Log to File) are never news, also when they lie in the watched folder.</summary>
    private static bool IsOwnLogFile(string path) =>
        EventPaths.NameOf(path).StartsWith(FileLogger.NamePrefix, StringComparison.OrdinalIgnoreCase);

    private static string TrimTrailingSeparator(string folder)
    {
        var trimmed = folder.Trim();
        // "C:\" must stay "C:\"; "C:\Data\" becomes "C:\Data".
        while (trimmed.Length > 3 && (trimmed.EndsWith('\\') || trimmed.EndsWith('/')))
            trimmed = trimmed.Substring(0, trimmed.Length - 1);
        return trimmed;
    }
}
