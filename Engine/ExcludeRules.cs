using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace MonitorFolder.Engine;

/// <summary>
/// Things the watcher should ignore: system noise on a whole disk, temp files, folders nobody
/// cares about. An excluded folder is skipped with everything below it.
///
/// A rule is one line, in one of three forms (slash and backslash are the same):
///
/// * a name or pattern, without a slash: <c>Cache</c>, <c>*.tmp</c>, <c>~$*</c>. It matches a file or
///   folder with that name anywhere below the watched folder. <c>*</c> and <c>?</c> work and case does not matter.
/// * a path relative to the watched folder: <c>Projects\Old</c> (has a slash inside) or <c>.\photos</c>
///   (only the photos folder at the top, not every folder with that name).
/// * an absolute path: <c>D:\Temp</c> or <c>\\server\share\Trash</c>.
///
/// Excluding a folder also covers a file moved into it (reported as Deleted) and out of it (Added),
/// as if the excluded part did not exist.
/// </summary>
public sealed class ExcludeRules
{
    public static readonly ExcludeRules Empty = new(Array.Empty<string>());

    /// <summary>The rules as the user wrote them, trimmed and without empty lines.</summary>
    public IReadOnlyList<string> Rules { get; }

    private readonly List<Regex> _names = new();
    private readonly List<string> _absolute = new();   // lower case, forward slashes, no trailing slash
    private readonly List<string> _relative = new();   // lower case, forward slashes

    public ExcludeRules(IEnumerable<string> lines)
    {
        var rules = new List<string>();
        foreach (var line in lines)
        {
            var rule = (line ?? "").Trim();
            if (rule.Length == 0) continue;
            var slashed = EventPaths.Normalize(rule);
            while (slashed.Length > 1 && slashed.EndsWith('/') && !IsDriveRoot(slashed))
                slashed = slashed.Substring(0, slashed.Length - 1);
            if (slashed.Length == 0 || slashed == "/") continue;
            rules.Add(rule);

            if (IsAbsolute(slashed))
            {
                _absolute.Add(slashed.ToLowerInvariant());
            }
            else if (slashed.StartsWith("./", StringComparison.Ordinal) || slashed.StartsWith('/'))
            {
                // ".\photos" and "\photos" both mean: the photos folder at the top of the watched folder.
                var below = (slashed.StartsWith("./", StringComparison.Ordinal)
                    ? slashed.Substring(2) : slashed.Substring(1)).TrimEnd('/');
                if (below.Length > 0) _relative.Add(below.ToLowerInvariant());
            }
            else if (slashed.Contains('/'))
            {
                _relative.Add(slashed.ToLowerInvariant());
            }
            else
            {
                _names.Add(PatternToRegex(slashed));
            }
        }
        Rules = rules;
    }

    public bool IsEmpty => Rules.Count == 0;

    private static bool IsDriveRoot(string slashed) =>
        slashed.Length == 3 && char.IsLetter(slashed[0]) && slashed[1] == ':' && slashed[2] == '/';

    /// <summary>C:/..., or //server/share/... (what \\server\share\... becomes).</summary>
    private static bool IsAbsolute(string slashed) =>
        slashed.StartsWith("//", StringComparison.Ordinal)
        || (slashed.Length >= 2 && char.IsLetter(slashed[0]) && slashed[1] == ':');

    private static Regex PatternToRegex(string pattern)
    {
        var escaped = Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".");
        return new Regex("^" + escaped + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    }

    /// <summary>True when a rule covers the watched folder itself, so nothing would be reported.</summary>
    public bool CoversRoot(string root) => Excludes(root, root);

    /// <summary>Is this path, somewhere below <paramref name="root"/>, excluded? Looks at every folder name on the way.</summary>
    public bool Excludes(string path, string root)
    {
        if (Rules.Count == 0) return false;
        var p = EventPaths.Normalize(path);
        var lower = p.ToLowerInvariant();
        foreach (var prefix in _absolute)
        {
            if (lower == prefix || lower.StartsWith(prefix + "/", StringComparison.Ordinal)
                || (prefix.EndsWith('/') && lower.StartsWith(prefix, StringComparison.Ordinal)))
                return true;
        }

        var r = EventPaths.Normalize(root);
        var baseDir = r.EndsWith('/') ? r : r + "/";
        if (!p.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase)) return false;
        var below = p.Substring(baseDir.Length);
        var belowLower = below.ToLowerInvariant();
        foreach (var prefix in _relative)
        {
            if (belowLower == prefix || belowLower.StartsWith(prefix + "/", StringComparison.Ordinal)) return true;
        }

        if (_names.Count == 0) return false;
        foreach (var part in below.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in _names)
                if (name.IsMatch(part)) return true;
        }
        return false;
    }
}
