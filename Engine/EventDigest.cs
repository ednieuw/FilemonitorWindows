using System;
using System.Collections.Generic;

namespace MonitorFolder.Engine;

/// <summary>
/// Many events of one kind in one folder, shown as one line: "400 items in D:\photos\2026".
/// The members are kept (up to a limit) so the line can be expanded again.
/// </summary>
public sealed class Burst
{
    public ChangeKind Kind { get; set; }
    /// <summary>The folder the items are in, as in the events' paths.</summary>
    public string Folder { get; set; } = "";
    /// <summary>How many events this stands for, also those beyond <see cref="Events"/>.</summary>
    public int Count { get; set; }
    /// <summary>The first events, in order, at most the detail limit.</summary>
    public List<ChangeEvent> Events { get; set; } = new();
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    /// <summary>The time of the last event.</summary>
    public DateTime Date { get; set; }
    /// <summary>All the events were about one path (a file being written over and over).</summary>
    public bool SameItem { get; set; }

    /// <summary>The same kind in the same folder, soon after.</summary>
    public bool CanMerge(Burst other) =>
        Kind == other.Kind && Folder == other.Folder
        && (other.Date - Date).TotalSeconds <= EventDigest.MergeWindowSeconds;

    public void Merge(Burst other)
    {
        SameItem = SameItem && other.SameItem && FirstName == other.FirstName;
        Count += other.Count;
        LastName = other.LastName;
        Date = other.Date;
        var room = Math.Max(0, EventDigest.DetailLimit - Events.Count);
        for (var i = 0; i < Math.Min(room, other.Events.Count); i++) Events.Add(other.Events[i]);
    }
}

/// <summary>One line of the digest: a single event, or a burst.</summary>
public sealed class DigestEntry
{
    public ChangeEvent? Single { get; }
    public Burst? Burst { get; }

    public DigestEntry(ChangeEvent single) { Single = single; }
    public DigestEntry(Burst burst) { Burst = burst; }
}

public static class EventDigest
{
    /// <summary>This many events of one kind in one folder within one screen update make a burst.</summary>
    public const int Threshold = 10;
    /// <summary>A burst remembers its first events only; the rest is in the totals and the log file.</summary>
    public const int DetailLimit = 500;
    /// <summary>A burst that goes on is one line: later events within this many seconds join it.</summary>
    public const double MergeWindowSeconds = 5;

    /// <summary>
    /// Groups a batch: events of one kind in one folder, when there are <paramref name="threshold"/>
    /// or more of them, become one burst at the place of the first of them. Everything else stays as
    /// it was, in order. Info lines never join a burst.
    /// </summary>
    public static List<DigestEntry> Group(IReadOnlyList<ChangeEvent> events, int threshold = Threshold)
    {
        var sizes = new Dictionary<(ChangeKind, string), int>();
        foreach (var e in events)
        {
            if (e.Kind == ChangeKind.Info) continue;
            var key = (e.Kind, e.Folder);
            sizes[key] = sizes.TryGetValue(key, out var n) ? n + 1 : 1;
        }

        var entries = new List<DigestEntry>();
        var burstAt = new Dictionary<(ChangeKind, string), Burst>();
        foreach (var e in events)
        {
            var key = (e.Kind, e.Folder);
            if (e.Kind == ChangeKind.Info || sizes[key] < threshold)
            {
                entries.Add(new DigestEntry(e));
                continue;
            }
            if (burstAt.TryGetValue(key, out var burst))
            {
                burst.Count++;
                burst.LastName = e.Name;
                burst.Date = e.Date;
                burst.SameItem = burst.SameItem && burst.Events[0].Path == e.Path;
                if (burst.Events.Count < DetailLimit) burst.Events.Add(e);
            }
            else
            {
                burst = new Burst
                {
                    Kind = e.Kind, Folder = e.Folder, Count = 1, Events = new List<ChangeEvent> { e },
                    FirstName = e.Name, LastName = e.Name, Date = e.Date, SameItem = true,
                };
                burstAt[key] = burst;
                entries.Add(new DigestEntry(burst));
            }
        }
        return entries;
    }
}
