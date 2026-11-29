using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MonitorFolder.Engine;

/// <summary>
/// A notification rule: when an event of one of these kinds happens (and, if there is text, on a path
/// that contains it), tell the user.
/// </summary>
public sealed class AlertRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public List<ChangeKind> Kinds { get; set; } = new() { ChangeKind.Deleted };
    /// <summary>Only paths that contain this (any case); empty means any path.</summary>
    public string Text { get; set; } = "";

    public bool Matches(ChangeEvent e)
    {
        if (e.Kind == ChangeKind.Info || !Kinds.Contains(e.Kind)) return false;
        return new EventFilter { Kinds = new HashSet<ChangeKind>(Kinds), Text = Text }.Matches(e);
    }
}

/// <summary>What is remembered for one watched folder: a disk and a NAS want different exclude lists and alerts.</summary>
public sealed class FolderSettings
{
    public List<string> ExcludeList { get; set; } = new();
    public List<AlertRule> Alerts { get; set; } = new();

    public FolderSettings Copy() => new()
    {
        ExcludeList = new List<string>(ExcludeList),
        Alerts = Alerts.ConvertAll(a => new AlertRule { Id = a.Id, Kinds = new List<ChangeKind>(a.Kinds), Text = a.Text }),
    };
}

/// <summary>Everything the app remembers between runs. Saved as JSON in %AppData%\MonitorFolder.</summary>
public sealed class AppSettings
{
    public string? LastFolder { get; set; }
    public List<string> RecentFolders { get; set; } = new();

    /// <summary>The most lines the log keeps; older lines are dropped.</summary>
    public int MaxLines { get; set; } = 1000;
    public bool CombineBursts { get; set; } = true;
    /// <summary>Network folders are watched with live events (default) or by scanning them every few seconds.</summary>
    public bool LiveNetwork { get; set; } = true;
    /// <summary>Seconds between checks of a network folder.</summary>
    public int PollSeconds { get; set; } = 5;
    /// <summary>Minutes between full scans of a big network share; 0 = quick checks off.</summary>
    public int FullScanMinutes { get; set; } = 5;
    public bool ShowDetails { get; set; } = true;
    /// <summary>"System" (follow Windows), "Light" or "Dark". Null until the user chooses: then Dark.</summary>
    public string? Look { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Appearance => Look ?? "Dark";
    /// <summary>Closing the window keeps the app running in the notification area.</summary>
    public bool KeepRunning { get; set; } = false;

    public bool LogToFile { get; set; }
    public string? LogFolder { get; set; }
    public LogFileFormat LogFormat { get; set; } = LogFileFormat.Csv;

    /// <summary>What a folder starts with the first time it is watched. Never carries alerts.</summary>
    public FolderSettings Template { get; set; } = new();
    public Dictionary<string, FolderSettings> Folders { get; set; } = new();

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool Maximized { get; set; }

    public static string Key(string folder) =>
        folder.Trim().TrimEnd('\\', '/').ToLowerInvariant();

    public bool HasSettings(string folder) => Folders.ContainsKey(Key(folder));

    /// <summary>The settings of a folder: its own, or a copy of the template.</summary>
    public FolderSettings For(string folder) =>
        Folders.TryGetValue(Key(folder), out var own) ? own : Template.Copy();

    public void Save(string folder, FolderSettings settings) => Folders[Key(folder)] = settings;

    /// <summary>"Use for new folders": the exclude list, not the alerts.</summary>
    public void SetTemplate(FolderSettings from) =>
        Template = new FolderSettings { ExcludeList = new List<string>(from.ExcludeList) };

    public void Remember(string folder)
    {
        LastFolder = folder;
        RecentFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        RecentFolders.Insert(0, folder);
        if (RecentFolders.Count > 10) RecentFolders.RemoveRange(10, RecentFolders.Count - 10);
    }

    // MARK: Files

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonitorFolder", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
        }
        catch
        {
            // A damaged file must never stop the app from starting.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch
        {
            // Not being able to remember is not worth an error message.
        }
    }
}

/// <summary>One notification to send: the rule that matched and what matched it.</summary>
public sealed record FiredAlert(AlertRule Rule, int Count, ChangeEvent First, ChangeEvent Last);

/// <summary>
/// Decides when a rule's matches become a notification. A rule fires at most once per cooldown;
/// matches that arrive in between are held and arrive together, as one notification with a count,
/// so a bulk delete is one alert and not thousands.
/// </summary>
public sealed class AlertEngine
{
    private sealed class Held
    {
        public int Count;
        public ChangeEvent First = null!;
        public ChangeEvent Last = null!;
    }

    private readonly Dictionary<Guid, DateTime> _lastFired = new();
    private readonly Dictionary<Guid, Held> _held = new();

    public TimeSpan Cooldown { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>True while some matches wait for their cooldown to end.</summary>
    public bool HasHeld => _held.Count > 0;

    /// <summary>Looks at a batch of events and returns the alerts that are due now.</summary>
    public List<FiredAlert> Process(IEnumerable<ChangeEvent> events, IReadOnlyList<AlertRule> rules, DateTime now)
    {
        foreach (var rule in rules)
        {
            foreach (var e in events)
            {
                if (!rule.Matches(e)) continue;
                if (_held.TryGetValue(rule.Id, out var held))
                {
                    held.Count++;
                    held.Last = e;
                }
                else
                {
                    _held[rule.Id] = new Held { Count = 1, First = e, Last = e };
                }
            }
        }
        return Due(rules, now);
    }

    /// <summary>The held alerts whose cooldown has ended. Rules that were removed meanwhile are dropped.</summary>
    public List<FiredAlert> Due(IReadOnlyList<AlertRule> rules, DateTime now)
    {
        var alerts = new List<FiredAlert>();
        foreach (var rule in rules)
        {
            if (!_held.TryGetValue(rule.Id, out var held)) continue;
            if (_lastFired.TryGetValue(rule.Id, out var last) && now - last < Cooldown) continue;
            alerts.Add(new FiredAlert(rule, held.Count, held.First, held.Last));
            _held.Remove(rule.Id);
            _lastFired[rule.Id] = now;
        }
        var known = new HashSet<Guid>();
        foreach (var rule in rules) known.Add(rule.Id);
        foreach (var id in new List<Guid>(_held.Keys))
            if (!known.Contains(id)) _held.Remove(id);
        return alerts;
    }
}
