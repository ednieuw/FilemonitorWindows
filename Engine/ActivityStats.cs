using System;
using System.Collections.Generic;
using System.Linq;

namespace MonitorFolder.Engine;

/// <summary>
/// What happened in the watched folder since watching began: totals, a per-minute history for the
/// chart, and where and in what the activity concentrates. Kept in memory for the session.
/// </summary>
public sealed class ActivityStats
{
    /// <summary>Events of one clock minute.</summary>
    public sealed class Minute
    {
        public DateTime Start { get; init; }
        public Dictionary<ChangeKind, int> Counts { get; } = new();
        public int Total => Counts.Values.Sum();
    }

    public sealed record Entry(string Name, int Count);
    public sealed record Peak(DateTime Start, int Count);

    private const int KeepMinutes = 60;
    private const int MaxKeys = 5_000;

    private readonly Dictionary<string, int> _folders = new();
    private readonly Dictionary<string, int> _types = new();

    /// <summary>The watched folder, so event paths can be made relative to it.</summary>
    public string Root { get; }
    public DateTime Since { get; }
    public Dictionary<ChangeKind, int> Totals { get; } = new();
    /// <summary>Oldest first, the last hour at most.</summary>
    public List<Minute> Minutes { get; } = new();
    /// <summary>The busiest minute since watching began.</summary>
    public Peak? Busiest { get; private set; }

    public ActivityStats(string root, DateTime since)
    {
        Root = root;
        Since = since;
    }

    public int Total => Totals.Values.Sum();

    public void Record(IEnumerable<ChangeEvent> events, DateTime now)
    {
        foreach (var e in events)
        {
            if (e.Kind == ChangeKind.Info) continue;
            Totals[e.Kind] = Totals.TryGetValue(e.Kind, out var n) ? n + 1 : 1;
            AddToMinute(e);
            Count(FolderOf(e.Path), _folders);
            Count(TypeOf(e), _types);
        }
        var oldest = MinuteStart(now).AddMinutes(-KeepMinutes);
        Minutes.RemoveAll(m => m.Start < oldest);
    }

    private void AddToMinute(ChangeEvent e)
    {
        var start = MinuteStart(e.Date);
        var minute = Minutes.Count > 0 && Minutes[^1].Start == start ? Minutes[^1] : Minutes.Find(m => m.Start == start);
        if (minute == null)
        {
            minute = new Minute { Start = start };
            Minutes.Add(minute);
            Minutes.Sort((a, b) => a.Start.CompareTo(b.Start));
        }
        minute.Counts[e.Kind] = minute.Counts.TryGetValue(e.Kind, out var n) ? n + 1 : 1;
        var total = minute.Total;
        if (Busiest == null || total > Busiest.Count) Busiest = new Peak(start, total);
    }

    private static void Count(string key, Dictionary<string, int> table)
    {
        if (!table.ContainsKey(key) && table.Count >= MaxKeys) key = "(other)";
        table[key] = table.TryGetValue(key, out var n) ? n + 1 : 1;
    }

    public static DateTime MinuteStart(DateTime date) =>
        new(date.Year, date.Month, date.Day, date.Hour, date.Minute, 0, date.Kind);

    /// <summary>
    /// The folder an event happened in, relative to the watched folder and at most two levels deep
    /// ("Projects\Alpha"), so a busy tree still sums up to a few lines.
    /// </summary>
    private string FolderOf(string path)
    {
        var root = EventPaths.Normalize(Root);
        var baseDir = root.EndsWith('/') ? root : root + "/";
        var p = EventPaths.Normalize(path);
        if (!p.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase)) return Loc.T("(outside)");
        var parts = p.Substring(baseDir.Length).Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 1) return Loc.T("(root)");
        return string.Join("\\", parts.Take(Math.Min(2, parts.Length - 1)));
    }

    /// <summary>".jpg", or "(folder)", "(hidden)" or "(no extension)".</summary>
    private static string TypeOf(ChangeEvent e)
    {
        if (e.IsDirectory) return Loc.T("(folder)");
        var name = e.Name;
        var dot = name.LastIndexOf('.');
        if (dot > 0 && dot < name.Length - 1) return name.Substring(dot).ToLowerInvariant();
        return name.StartsWith('.') ? Loc.T("(hidden)") : Loc.T("(no extension)");
    }

    public List<Entry> TopFolders(int limit) => Top(_folders, limit);
    public List<Entry> TopTypes(int limit) => Top(_types, limit);

    private static List<Entry> Top(Dictionary<string, int> table, int limit) =>
        table.Select(kv => new Entry(kv.Key, kv.Value))
             .OrderByDescending(x => x.Count).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
             .Take(limit).ToList();

    /// <summary>Events in the clock minute that <paramref name="now"/> falls in.</summary>
    public int ThisMinute(DateTime now)
    {
        var start = MinuteStart(now);
        return Minutes.Find(m => m.Start == start)?.Total ?? 0;
    }
}
