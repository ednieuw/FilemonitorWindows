using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MonitorFolder.Engine;

// A port of the Mac engine's PollingMonitor, QuickScan and Snapshot (MonitorFolderKit). Used for network
// folders: it scans the folder every few seconds and compares with the scan before, so changes made by
// other computers are found also when the file server does not announce them.

/// <summary>What one scan remembers about a file or folder. Paths in a snapshot are relative to the watched folder, with backslashes.</summary>
public readonly record struct FileStamp(bool IsDirectory, long Size, long Modified);

/// <summary>How often a network folder is checked.</summary>
/// <param name="IntervalSeconds">Seconds between checks.</param>
/// <param name="FullScanMinutes">Minutes between full scans of a big share; 0 switches the quick checks off.</param>
/// <param name="LiveNetwork">Watch network folders with live events (FileSystemWatcher) instead of scanning them.</param>
public sealed record PollOptions(int IntervalSeconds, int FullScanMinutes, bool LiveNetwork = true);

/// <summary>What the poller is doing, for the status line.</summary>
public sealed record PollStatus(bool Scanning, int Items, TimeSpan ScanElapsed, bool Quick, TimeSpan Interval, TimeSpan FullScanEvery);

internal sealed class ScanResult
{
    public Dictionary<string, FileStamp> Snapshot = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Folders that could not be read this time. What was below them is carried over, not reported as deleted.</summary>
    public List<string> Unreadable = new();
}

internal static class SnapshotScanner
{
    /// <summary>What is directly in a folder ("" is the watched folder), or null if it cannot be read.</summary>
    public static List<(string Name, FileStamp Stamp)>? List(string root, string dir, ExcludeRules rules)
    {
        try
        {
            var full = dir.Length == 0 ? root : Path.Combine(root, dir);
            var result = new List<(string, FileStamp)>();
            var useRules = rules.Rules.Count > 0;
            foreach (var entry in new DirectoryInfo(full).EnumerateFileSystemInfos())
            {
                try
                {
                    // A link to a folder is not a folder: following it could loop or read a tree twice.
                    var isDir = (entry.Attributes & FileAttributes.Directory) != 0
                             && (entry.Attributes & FileAttributes.ReparsePoint) == 0;
                    if (useRules && rules.Excludes(entry.FullName, root)) continue;
                    var size = !isDir && entry is FileInfo file ? file.Length : 0;
                    result.Add((entry.Name, new FileStamp(isDir, size, entry.LastWriteTimeUtc.Ticks)));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Why the watched folder cannot be read, in words; null if it can.</summary>
    public static string? ReadError(string root)
    {
        try
        {
            if (!Directory.Exists(root))
                return Loc.T("Cannot read this folder. For a network share: is it still connected?");
            using var e = Directory.EnumerateFileSystemEntries(root).GetEnumerator();
            e.MoveNext();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Walks the whole tree, six folders at once (on a slow link most of the time is waiting for the server).
    /// Null when the watched folder cannot be read or the scan was cancelled.</summary>
    public static ScanResult? Scan(string root, ExcludeRules rules, Action<int>? progress, CancellationToken ct)
    {
        var rootListing = List(root, "", rules);
        if (rootListing == null) return null;

        var snapshot = new ConcurrentDictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
        var unreadable = new ConcurrentBag<string>();
        var level = new List<string> { "" };
        var preread = rootListing;
        try
        {
            while (level.Count > 0)
            {
                var next = new ConcurrentBag<string>();
                var options = new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct };
                Parallel.ForEach(level, options, dir =>
                {
                    var listing = dir.Length == 0 && preread != null ? preread : List(root, dir, rules);
                    if (listing == null) { unreadable.Add(dir); return; }
                    foreach (var (name, stamp) in listing)
                    {
                        var path = dir.Length == 0 ? name : dir + "\\" + name;
                        snapshot[path] = stamp;
                        if (stamp.IsDirectory) next.Add(path);
                    }
                    progress?.Invoke(snapshot.Count);
                });
                preread = null;
                level = next.ToList();
            }
        }
        catch (OperationCanceledException) { return null; }

        return new ScanResult
        {
            Snapshot = new Dictionary<string, FileStamp>(snapshot, StringComparer.OrdinalIgnoreCase),
            Unreadable = unreadable.ToList(),
        };
    }

    /// <summary>Adds back what lay below unreadable folders in the previous scan.</summary>
    public static Dictionary<string, FileStamp> CarryOver(ScanResult result, Dictionary<string, FileStamp> previous)
    {
        if (result.Unreadable.Count == 0) return result.Snapshot;
        var merged = new Dictionary<string, FileStamp>(result.Snapshot, StringComparer.OrdinalIgnoreCase);
        foreach (var (path, stamp) in previous)
        {
            if (merged.ContainsKey(path)) continue;
            if (result.Unreadable.Any(u => path.StartsWith(u + "\\", StringComparison.OrdinalIgnoreCase)))
                merged[path] = stamp;
        }
        return merged;
    }
}

internal static class SnapshotDiff
{
    /// <summary>Turns two scans into the events a FileSystemWatcher would have raised. Windows gives no cheap
    /// file identity over a network, so a file that disappeared at one path and appeared at another with the same
    /// size and modification time (and no other file like it) counts as a rename; so does a folder whose files
    /// all did. A change of a folder's own time is not reported.</summary>
    public static List<ChangeEvent> Events(Dictionary<string, FileStamp> old, Dictionary<string, FileStamp> now, string root, DateTime date)
    {
        var created = new List<string>();
        var deleted = new List<string>();
        var changed = new List<string>();

        foreach (var (path, stamp) in now)
        {
            if (!old.TryGetValue(path, out var was)) { created.Add(path); continue; }
            if (was.IsDirectory != stamp.IsDirectory) { deleted.Add(path); created.Add(path); }
            else if (!stamp.IsDirectory && (was.Size != stamp.Size || was.Modified != stamp.Modified)) changed.Add(path);
        }
        foreach (var path in old.Keys)
            if (!now.ContainsKey(path)) deleted.Add(path);

        // Pair deletes with adds that are really the same file.
        var deletedByKey = new Dictionary<(long, long), List<string>>();
        foreach (var path in deleted)
            if (old.TryGetValue(path, out var s) && !s.IsDirectory)
                (deletedByKey.TryGetValue((s.Size, s.Modified), out var l) ? l : deletedByKey[(s.Size, s.Modified)] = new()).Add(path);
        var createdByKey = new Dictionary<(long, long), List<string>>();
        foreach (var path in created)
            if (now.TryGetValue(path, out var s) && !s.IsDirectory)
                (createdByKey.TryGetValue((s.Size, s.Modified), out var l) ? l : createdByKey[(s.Size, s.Modified)] = new()).Add(path);

        var pairs = new List<(string From, string To)>();
        foreach (var (key, from) in deletedByKey)
            if (from.Count == 1 && createdByKey.TryGetValue(key, out var to) && to.Count == 1
                && !string.Equals(from[0], to[0], StringComparison.OrdinalIgnoreCase))
                pairs.Add((from[0], to[0]));

        // A renamed folder: its files "moved" too. Keep only the folder.
        var deletedSet = new HashSet<string>(deleted, StringComparer.OrdinalIgnoreCase);
        var createdSet = new HashSet<string>(created, StringComparer.OrdinalIgnoreCase);
        var folderRenames = new List<(string From, string To)>();
        foreach (var (from, to) in pairs)
        {
            var a = from.Split('\\');
            var b = to.Split('\\');
            var k = 0;
            while (k < a.Length && k < b.Length && string.Equals(a[a.Length - 1 - k], b[b.Length - 1 - k], StringComparison.OrdinalIgnoreCase)) k++;
            if (k == 0 || k >= a.Length || k >= b.Length) continue;
            var fromFolder = string.Join("\\", a.Take(a.Length - k));
            var toFolder = string.Join("\\", b.Take(b.Length - k));
            if (old.TryGetValue(fromFolder, out var fs) && fs.IsDirectory && deletedSet.Contains(fromFolder)
                && now.TryGetValue(toFolder, out var ts) && ts.IsDirectory && createdSet.Contains(toFolder)
                && !folderRenames.Contains((fromFolder, toFolder)))
                folderRenames.Add((fromFolder, toFolder));
        }
        var dropDeleted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dropCreated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (fromFolder, toFolder) in folderRenames)
        {
            foreach (var d in deleted)
            {
                if (!(string.Equals(d, fromFolder, StringComparison.OrdinalIgnoreCase)
                      || d.StartsWith(fromFolder + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                var counterpart = toFolder + d.Substring(fromFolder.Length);
                if (!createdSet.Contains(counterpart)) continue;
                dropDeleted.Add(d);
                dropCreated.Add(counterpart);
            }
        }

        var pairedFrom = new HashSet<string>(pairs.Select(p => p.From), StringComparer.OrdinalIgnoreCase);
        var pairedTo = new HashSet<string>(pairs.Select(p => p.To), StringComparer.OrdinalIgnoreCase);
        string Full(string relative) => root + "\\" + relative;

        var events = new List<ChangeEvent>();
        foreach (var path in deleted.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            if (!pairedFrom.Contains(path) && !dropDeleted.Contains(path))
                events.Add(new(ChangeKind.Deleted, Full(path), null, date, old.TryGetValue(path, out var s) && s.IsDirectory));
        foreach (var (from, to) in pairs.OrderBy(p => p.To, StringComparer.OrdinalIgnoreCase))
            if (!dropDeleted.Contains(from))
                events.Add(new(ChangeKind.Renamed, Full(to), Full(from), date, false));
        foreach (var (from, to) in folderRenames.OrderBy(p => p.To, StringComparer.OrdinalIgnoreCase))
            events.Add(new(ChangeKind.Renamed, Full(to), Full(from), date, true));
        foreach (var path in created.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            if (!pairedTo.Contains(path) && !dropCreated.Contains(path))
                events.Add(new(ChangeKind.Added, Full(path), null, date, now.TryGetValue(path, out var s) && s.IsDirectory));
        foreach (var path in changed.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            events.Add(new(ChangeKind.Changed, Full(path), null, date, false));
        return events;
    }
}

/// <summary>
/// A scan kept between checks, with an index of which folder holds what, so that a quick check can reuse
/// everything that has not changed instead of reading the whole share again. A quick check lists the watched
/// folder and then only the folders that changed their modification time, are new, or hold other folders.
/// A folder with only files in it and an unchanged time is not read at all; what a quick check cannot see is a
/// file rewritten in place inside such a folder, which the next full scan does.
/// </summary>
internal sealed class ScanState
{
    public Dictionary<string, FileStamp> Snapshot { get; private set; }
    private readonly Dictionary<string, List<string>> _children = new(StringComparer.OrdinalIgnoreCase);
    private bool _indexed;
    private readonly string _root;
    private readonly ExcludeRules _rules;

    private HashSet<string> _touched = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, FileStamp> _oldStamps = new(StringComparer.OrdinalIgnoreCase);

    public ScanState(Dictionary<string, FileStamp> snapshot, string root, ExcludeRules rules)
    {
        Snapshot = snapshot;
        _root = root;
        _rules = rules;
    }

    public int Count => Snapshot.Count;

    /// <summary>Brings the state up to date and says what changed. Null when the watched folder cannot be read or the check was cancelled.</summary>
    public (Dictionary<string, FileStamp> Old, Dictionary<string, FileStamp> New)? QuickUpdate(CancellationToken ct)
    {
        if (!_indexed) BuildIndex();
        _touched = new(StringComparer.OrdinalIgnoreCase);
        _oldStamps = new(StringComparer.OrdinalIgnoreCase);

        var first = List("");
        if (first == null) return null;
        var queue = new List<string> { "" };
        var head = 0;
        while (head < queue.Count)
        {
            if (ct.IsCancellationRequested) return null;
            var dir = queue[head++];
            List<(string Name, FileStamp Stamp)>? listing;
            if (first != null) { listing = first; first = null; }
            else
            {
                listing = List(dir);
                if (listing == null) continue;      // cannot be read now: what we know about it stays
            }
            Reconcile(dir, listing, queue);
        }

        var now = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in _touched)
            if (Snapshot.TryGetValue(path, out var stamp)) now[path] = stamp;
        return (_oldStamps, now);
    }

    private void Reconcile(string dir, List<(string Name, FileStamp Stamp)> listing, List<string> queue)
    {
        var prefix = dir.Length == 0 ? "" : dir + "\\";
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var now = new List<string>();
        foreach (var (name, stamp) in listing)
        {
            var path = prefix + name;
            present.Add(path);
            now.Add(path);
            var had = Snapshot.TryGetValue(path, out var old);
            if (stamp.IsDirectory)
            {
                if (!had || !old.IsDirectory)
                {
                    // A new folder, or a file that became one: everything in it is new.
                    if (had) Remove(path);
                    Set(path, stamp);
                    ScanFully(path);
                }
                else
                {
                    if (old != stamp) Set(path, stamp);
                    if (old.Modified != stamp.Modified || HasSubfolders(path)) queue.Add(path);
                }
            }
            else
            {
                if (had && old.IsDirectory) RemoveBelow(path);
                if (!had || old != stamp) Set(path, stamp);
            }
        }
        if (_children.TryGetValue(dir, out var before))
            foreach (var path in before.ToList())
                if (!present.Contains(path)) Remove(path);
        _children[dir] = now;
    }

    /// <summary>Reads a whole new folder, all levels.</summary>
    private void ScanFully(string start)
    {
        var stack = new Stack<string>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            var listing = List(dir);
            if (listing == null) { _children[dir] = new(); continue; }
            var inside = new List<string>();
            foreach (var (name, stamp) in listing)
            {
                var path = dir + "\\" + name;
                inside.Add(path);
                Set(path, stamp);
                if (stamp.IsDirectory) stack.Push(path);
            }
            _children[dir] = inside;
        }
    }

    private void Touch(string path)
    {
        if (_touched.Add(path) && Snapshot.TryGetValue(path, out var old)) _oldStamps[path] = old;
    }

    private void Set(string path, FileStamp stamp)
    {
        Touch(path);
        Snapshot[path] = stamp;
    }

    private void Remove(string path)
    {
        RemoveBelow(path);
        Touch(path);
        Snapshot.Remove(path);
        _children.Remove(path);
    }

    private void RemoveBelow(string folder)
    {
        if (!_children.TryGetValue(folder, out var list)) return;
        foreach (var path in list.ToList()) Remove(path);
        _children.Remove(folder);
    }

    private bool HasSubfolders(string folder) =>
        _children.TryGetValue(folder, out var list) && list.Any(p => Snapshot.TryGetValue(p, out var s) && s.IsDirectory);

    private List<(string Name, FileStamp Stamp)>? List(string dir) => SnapshotScanner.List(_root, dir, _rules);

    private void BuildIndex()
    {
        _children.Clear();
        foreach (var path in Snapshot.Keys)
        {
            var cut = path.LastIndexOf('\\');
            var parent = cut < 0 ? "" : path.Substring(0, cut);
            if (!_children.TryGetValue(parent, out var list)) _children[parent] = list = new();
            list.Add(path);
        }
        _indexed = true;
    }
}

/// <summary>
/// Watches a folder by scanning it now and then and comparing with the scan before. The wait between scans
/// is at least as long as a scan took, so a slow share is never scanned back to back. Once a full scan takes
/// two seconds or more, the scans in between become quick checks and a full scan happens only every
/// <c>fullEvery</c>.
/// </summary>
internal sealed class NetworkPoller
{
    private static readonly TimeSpan SlowScan = TimeSpan.FromSeconds(2);

    private readonly string _root;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _fullEvery;
    private readonly ExcludeRules _rules;
    private readonly Action<IReadOnlyList<ChangeEvent>> _onEvents;
    private readonly Action<MonitorState, string?, PollStatus> _onStatus;
    private readonly CancellationTokenSource _cts = new();

    private ScanState? _state;
    private bool _available = true;
    private bool _quickMode;
    private DateTime _lastFull = DateTime.MinValue;
    private int _seen;

    public NetworkPoller(string root, PollOptions options, ExcludeRules rules,
        Action<IReadOnlyList<ChangeEvent>> onEvents, Action<MonitorState, string?, PollStatus> onStatus)
    {
        _root = root;
        _interval = TimeSpan.FromSeconds(Math.Max(1, options.IntervalSeconds));
        var full = TimeSpan.FromMinutes(Math.Max(0, options.FullScanMinutes));
        _fullEvery = full < _interval ? _interval : full;
        _rules = rules;
        _onEvents = onEvents;
        _onStatus = onStatus;
    }

    public void Start() => Task.Run(Loop);

    public void Stop() => _cts.Cancel();

    private bool Stopped => _cts.IsCancellationRequested;

    private PollStatus Status(bool scanning, TimeSpan elapsed = default) =>
        new(scanning, scanning ? _seen : _state?.Count ?? 0, elapsed, _quickMode, _interval, _quickMode ? _fullEvery : TimeSpan.Zero);

    private async Task Loop()
    {
        var watch = new Stopwatch();
        while (!Stopped)
        {
            try
            {
                watch.Restart();
                var quick = _quickMode && _state != null && DateTime.UtcNow - _lastFull < _fullEvery;
                if (quick) QuickCheck(_state!); else FullScan();
                if (Stopped) return;
                var took = watch.Elapsed;
                // A quick check is cheap: after a long full scan the next one need not wait as long.
                var nextIsQuick = _quickMode && _state != null && DateTime.UtcNow - _lastFull < _fullEvery;
                var wait = !quick && nextIsQuick ? _interval : (took > _interval ? took : _interval);
                await Task.Delay(wait, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                // Never let the loop die: report and try again.
                if (Stopped) return;
                MarkUnavailable(ex.Message);
                try { await Task.Delay(_interval, _cts.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
        }
    }

    private void MarkAvailable()
    {
        if (_available) return;
        _available = true;
        _onEvents(new[] { ChangeEvent.Notice(Loc.T("Folder is available again")) });
    }

    private void MarkUnavailable(string? reason = null)
    {
        var problem = reason ?? SnapshotScanner.ReadError(_root);
        if (_available)
        {
            _available = false;
            _onEvents(new[] { ChangeEvent.Notice(Loc.T("Folder is not available")) });
        }
        _onStatus(MonitorState.Unavailable, problem, Status(false));
    }

    private void QuickCheck(ScanState state)
    {
        var delta = state.QuickUpdate(_cts.Token);
        if (delta == null)
        {
            if (!Stopped) MarkUnavailable();
            return;
        }
        MarkAvailable();
        var events = SnapshotDiff.Events(delta.Value.Old, delta.Value.New, _root, DateTime.Now);
        if (events.Count > 0) _onEvents(events);
        _onStatus(MonitorState.Watching, null, Status(false));
    }

    private void FullScan()
    {
        var watch = Stopwatch.StartNew();
        var baseline = _state == null;
        _seen = 0;
        // A big share takes a while: every second the screen is told how many items have been seen and for
        // how long, also when the server makes a read hang. Only for the first scan, which has no baseline yet.
        using var heartbeat = baseline
            ? new Timer(_ => _onStatus(MonitorState.Starting, null, Status(true, watch.Elapsed)), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1))
            : null;
        if (baseline) _onStatus(MonitorState.Starting, null, Status(true, watch.Elapsed));

        var result = SnapshotScanner.Scan(_root, _rules, n => Volatile.Write(ref _seen, n), _cts.Token);
        heartbeat?.Dispose();
        var took = watch.Elapsed;
        if (Stopped) return;
        if (result == null) { MarkUnavailable(); return; }

        MarkAvailable();
        _lastFull = DateTime.UtcNow;
        if (_state != null)
        {
            var now = SnapshotScanner.CarryOver(result, _state.Snapshot);
            var events = SnapshotDiff.Events(_state.Snapshot, now, _root, DateTime.Now);
            _state = new ScanState(now, _root, _rules);
            if (events.Count > 0) _onEvents(events);
        }
        else
        {
            _state = new ScanState(result.Snapshot, _root, _rules);      // the baseline: nothing to report
            _onEvents(new[] { ChangeEvent.Notice(Loc.F("Scan complete: {0} items in {1}. Changes are reported from now on.",
                _state.Count.ToString("N0"), Loc.F("{0} seconds", (int)Math.Round(took.TotalSeconds)))) });
        }
        // A scan that takes this long makes the quick checks worth it, as long as a full scan is allowed to be much rarer than a check.
        _quickMode = took >= SlowScan && _fullEvery > _interval * 2;
        _onStatus(MonitorState.Watching, null, Status(false));
    }
}
