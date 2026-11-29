using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MonitorFolder.Engine;

/// <summary>
/// What the log shows: which kinds of events, and optionally only paths that contain some text.
/// It only decides what is displayed; the totals, the log file and the exclude list are not affected.
/// </summary>
public sealed class EventFilter
{
    /// <summary>Which of Changed, Added, Deleted and Renamed are shown. Info lines are always shown.</summary>
    public HashSet<ChangeKind> Kinds { get; set; } = new(ChangeKindExtensions.Counted);

    public string Text { get; set; } = "";

    private string Needle => (Text ?? "").Trim();

    /// <summary>True when something is filtered out.</summary>
    public bool IsActive => Kinds.Count != ChangeKindExtensions.Counted.Length || Needle.Length > 0;

    public bool Allows(ChangeKind kind) => kind == ChangeKind.Info || Kinds.Contains(kind);

    public bool Matches(ChangeEvent e)
    {
        if (!Allows(e.Kind)) return false;
        return Needle.Length == 0 || Contains(e.Path) || (e.OldPath != null && Contains(e.OldPath));
    }

    /// <summary>
    /// A burst line stands for many events: it matches when its kind is shown and, with a text
    /// filter, when its folder or any listed item matches.
    /// </summary>
    public bool Matches(Burst b)
    {
        if (!Allows(b.Kind)) return false;
        return Needle.Length == 0 || Contains(b.Folder) || b.Events.Any(e => Matches(e));
    }

    private bool Contains(string path) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(
            path, Needle, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}
