using System;

namespace MonitorFolder.Engine;

/// <summary>
/// The four events of System.IO.FileSystemWatcher, plus an informational line for things the
/// original had no way to say (dropped events, share gone).
/// </summary>
public enum ChangeKind
{
    Changed,
    Added,
    Deleted,
    Renamed,
    Info,
}

public static class ChangeKindExtensions
{
    /// <summary>The name used in log files, whatever the language of the screen.</summary>
    public static string EnglishName(this ChangeKind kind) => kind switch
    {
        ChangeKind.Changed => "Changed",
        ChangeKind.Added => "Added",
        ChangeKind.Deleted => "Deleted",
        ChangeKind.Renamed => "Renamed",
        _ => "Info",
    };

    /// <summary>The four kinds that are counted and can be filtered.</summary>
    public static readonly ChangeKind[] Counted =
    {
        ChangeKind.Changed, ChangeKind.Added, ChangeKind.Deleted, ChangeKind.Renamed,
    };
}

/// <summary>One thing that happened in the watched folder.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Path">Full path. For a rename this is the new path, like FullPath in .NET.</param>
/// <param name="OldPath">Only for a rename: the path before it (OldFullPath in .NET).</param>
/// <param name="Date">When we saw it, local time.</param>
/// <param name="IsDirectory">A folder rather than a file; best effort, a deleted item cannot be asked.</param>
public sealed record ChangeEvent(ChangeKind Kind, string Path, string? OldPath, DateTime Date, bool IsDirectory)
{
    public static ChangeEvent Notice(string text) =>
        new(ChangeKind.Info, text, null, DateTime.Now, false);

    /// <summary>The folder the item is in.</summary>
    public string Folder => EventPaths.FolderOf(Path);

    /// <summary>The name of the item itself.</summary>
    public string Name => EventPaths.NameOf(Path);
}

public static class EventPaths
{
    public static string FolderOf(string path)
    {
        try { return System.IO.Path.GetDirectoryName(path) ?? ""; }
        catch (ArgumentException) { return ""; }
    }

    public static string NameOf(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var cut = trimmed.LastIndexOfAny(new[] { '\\', '/' });
        return cut < 0 ? trimmed : trimmed.Substring(cut + 1);
    }

    /// <summary>The path with forward slashes only, for comparing. Not for opening files.</summary>
    public static string Normalize(string path) => path.Replace('\\', '/');
}
