using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace MonitorFolder.Engine;

/// <summary>How events are written to a file.</summary>
public enum LogFileFormat
{
    /// <summary>One readable line per event.</summary>
    Text,
    /// <summary>time,event,item,path,old_path: one row per event, for a spreadsheet.</summary>
    Csv,
}

/// <summary>
/// Turns events into the lines of a log file. Dates are written the same way on every computer
/// (not in the reader's language), so files sort and parse. Event names are always English.
/// </summary>
public static class EventLogFormatter
{
    public const string CsvHeader = "time,event,item,path,old_path";

    public static string Extension(LogFileFormat format) => format == LogFileFormat.Csv ? "csv" : "log";

    /// <summary>2026-11-26 17:02:51  Added    D:\path\file, and for a rename "  (was D:\old\path)".</summary>
    public static string TextLine(ChangeEvent e)
    {
        var line = e.Date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                   + "  " + e.Kind.EnglishName().PadRight(7) + "  " + e.Path;
        if (e.OldPath != null) line += "  (was " + e.OldPath + ")";
        return line;
    }

    /// <summary>2026-11-26T17:02:51+01:00,Added,file,D:\path\file,</summary>
    public static string CsvLine(ChangeEvent e)
    {
        var stamp = new DateTimeOffset(e.Date).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        return string.Join(",", new[]
        {
            stamp, e.Kind.EnglishName(), e.IsDirectory ? "folder" : "file", e.Path, e.OldPath ?? "",
        }.Select(CsvField));
    }

    /// <summary>A field is quoted when it holds a comma, a quote or a line break; a quote inside is doubled.</summary>
    private static string CsvField(string value)
    {
        if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public static string Line(ChangeEvent e, LogFileFormat format) =>
        format == LogFileFormat.Csv ? CsvLine(e) : TextLine(e);

    /// <summary>A whole file: the header (CSV only) and a line per event.</summary>
    public static string Document(IEnumerable<ChangeEvent> events, LogFileFormat format)
    {
        var sb = new StringBuilder();
        if (format == LogFileFormat.Csv) sb.Append(CsvHeader).Append("\r\n");
        foreach (var e in events) sb.Append(Line(e, format)).Append("\r\n");
        return sb.ToString();
    }
}

/// <summary>
/// Appends every event to a file in a folder, one file per day:
/// "MonitorFolder log &lt;name&gt; &lt;yyyy-MM-dd&gt;.csv" (or .log). It carries on in a new file after midnight
/// and picks up an existing file of the same day, so a restart does not lose or duplicate anything.
/// If the folder cannot be written (disk full, share gone) it reports that once and tries again
/// with the next events.
///
/// The writing happens on a thread of its own, in the order the events came in, so a slow or
/// disconnected network drive never makes the screen wait.
/// </summary>
public sealed class FileLogger : IDisposable
{
    /// <summary>The start of every log file name; the monitor ignores names that start like this.</summary>
    public const string NamePrefix = "MonitorFolder log ";

    private readonly string _folder;
    private readonly string _name;
    private readonly LogFileFormat _format;
    private readonly Action<string?, int> _onStatus;   // (error or null, events written so far)
    private readonly BlockingCollection<IReadOnlyList<ChangeEvent>> _queue = new();
    private readonly Thread _thread;
    private int _written;
    private string? _failure;

    public FileLogger(string folder, string watchedName, LogFileFormat format, Action<string?, int> onStatus)
    {
        _folder = folder;
        _name = Safe(watchedName);
        _format = format;
        _onStatus = onStatus;
        _thread = new Thread(Run) { IsBackground = true, Name = "MonitorFolder log writer" };
        _thread.Start();
    }

    public static string FileName(string watchedName, string day, LogFileFormat format) =>
        $"{NamePrefix}{Safe(watchedName)} {day}.{EventLogFormatter.Extension(format)}";

    private static string Safe(string name)
    {
        foreach (var bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '-');
        return name;
    }

    public string CurrentFileName => FileName(_name, DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), _format);

    /// <summary>Queues events to be written. Returns at once.</summary>
    public void Append(IReadOnlyList<ChangeEvent> events)
    {
        if (events.Count == 0) return;
        try { _queue.Add(events); }
        catch (InvalidOperationException) { /* already closed */ }
    }

    private void Run()
    {
        foreach (var batch in _queue.GetConsumingEnumerable()) Write(batch);
    }

    private void Write(IReadOnlyList<ChangeEvent> events)
    {
        try
        {
            foreach (var group in events.GroupBy(e => e.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))
            {
                var path = Path.Combine(_folder, FileName(_name, group.Key, _format));
                var text = new StringBuilder();
                if (!File.Exists(path) && _format == LogFileFormat.Csv)
                    text.Append(EventLogFormatter.CsvHeader).Append("\r\n");
                foreach (var e in group) text.Append(EventLogFormatter.Line(e, _format)).Append("\r\n");
                // UTF-8 with a byte order mark so Excel and Notepad read the names right.
                File.AppendAllText(path, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                _written += group.Count();
            }
            _failure = null;
            _onStatus(null, _written);
        }
        catch (Exception ex)
        {
            if (ex.Message != _failure)
            {
                _failure = ex.Message;
                _onStatus(ex.Message, _written);
            }
        }
    }

    /// <summary>Waits (a few seconds at most) until what was queued is written, then stops.</summary>
    public void Dispose()
    {
        _queue.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(3));
    }
}
