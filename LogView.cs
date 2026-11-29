using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using MonitorFolder.Engine;

namespace MonitorFolder;

/// <summary>One line of the log: a single event, or a burst standing for many.</summary>
public sealed class LogLine
{
    public ChangeEvent? Event { get; }
    public Burst? Burst { get; }

    /// <summary>The paragraph that shows this line, while it is on screen.</summary>
    public Paragraph? Paragraph { get; set; }

    public LogLine(ChangeEvent e) { Event = e; }
    public LogLine(Burst b) { Burst = b; }

    public bool IsBurst => Burst != null;
    public ChangeKind Kind => Event?.Kind ?? Burst!.Kind;

    /// <summary>The line as written in the log: "Added: 11-11-2026 22:16:03 |D:\folder\file".</summary>
    public string Text => Burst != null ? LineText.Of(Burst) : LineText.Of(Event!);
}

/// <summary>Builds the text of a log line in the language of the screen.</summary>
public static class LineText
{
    private static string Stamp(DateTime date) => date.ToString("G", CultureInfo.CurrentCulture);

    public static string Of(ChangeEvent e)
    {
        var head = Loc.Kind(e.Kind) + ": " + Stamp(e.Date) + " |" + e.Path;
        if (e.Kind == ChangeKind.Renamed && e.OldPath != null)
            head += "  (" + Loc.T("was") + " " + e.OldPath + ")";
        return head;
    }

    public static string Of(Burst b)
    {
        var head = Loc.Kind(b.Kind) + ": " + Stamp(b.Date) + " |";
        if (b.SameItem && b.Events.Count > 0)
            return head + b.Events[0].Path + "  (" + Loc.F("{0} times", b.Count.ToString("N0", CultureInfo.CurrentCulture)) + ")";
        var span = b.FirstName == b.LastName ? b.FirstName : b.FirstName + " … " + b.LastName;
        return head + Loc.F("{0} items in {1}", b.Count.ToString("N0", CultureInfo.CurrentCulture), b.Folder) + "  (" + span + ")";
    }
}

/// <summary>
/// A read-only colour log on a RichTextBox, the control the original used: it wraps long paths, and
/// selecting and copying work as people expect. Keeps the newest line in view until the reader
/// scrolls up ("following"), and can jump back to it.
/// </summary>
public sealed class LogView
{
    public RichTextBox Box { get; }

    /// <summary>True while the newest line is kept in view.</summary>
    public bool Following { get; private set; } = true;

    /// <summary>Raised when <see cref="Following"/> changes, so a "Latest" button can show or hide.</summary>
    public event Action? FollowingChanged;

    /// <summary>Raised when the reader clicks "▸ show" on a burst.</summary>
    public event Action<LogLine>? ExpandRequested;

    private bool _scrollQueued;

    public LogView(RichTextBox box)
    {
        Box = box;
        Box.IsReadOnly = true;
        Box.IsDocumentEnabled = true;           // so the "▸ show" link can be clicked
        Box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Box.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Box.FontFamily = new FontFamily("Tahoma");
        Box.FontSize = 13;
        // A FlowDocument has its own defaults (Times New Roman, justified), so set the font on it too.
        Box.Document = new FlowDocument
        {
            PagePadding = new Thickness(6, 4, 6, 4),
            FontFamily = new FontFamily("Tahoma"),
            FontSize = 13,
            TextAlignment = TextAlignment.Left,
        };
        Box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScroll));
    }

    private FlowDocument Document => Box.Document;

    public int Count => Document.Blocks.Count;

    // MARK: Content

    private Paragraph MakeParagraph(LogLine line)
    {
        var run = new Run(line.Text);
        var brush = Theme.TextBrush(line.Kind);
        if (brush != null) run.Foreground = brush;
        var paragraph = new Paragraph(run) { Margin = new Thickness(0), Tag = line };
        if (line.Kind == ChangeKind.Info) run.FontStyle = FontStyles.Italic;
        if (line.IsBurst)
        {
            var link = new Hyperlink(new Run("  " + Loc.T("▸ show"))) { Tag = line };
            link.Click += (_, _) => ExpandRequested?.Invoke(line);
            paragraph.Inlines.Add(link);
        }
        line.Paragraph = paragraph;
        return paragraph;
    }

    public void Append(LogLine line)
    {
        Document.Blocks.Add(MakeParagraph(line));
        ScrollIfFollowing();
    }

    public void AppendRange(IEnumerable<LogLine> lines)
    {
        foreach (var line in lines) Document.Blocks.Add(MakeParagraph(line));
        ScrollIfFollowing();
    }

    /// <summary>Drops a line from the screen (the oldest, when the log is full).</summary>
    public void Remove(LogLine line)
    {
        if (line.Paragraph != null) Document.Blocks.Remove(line.Paragraph);
        line.Paragraph = null;
    }

    /// <summary>Puts the lines of an expanded burst where the burst was.</summary>
    public void Replace(LogLine burst, IEnumerable<LogLine> with)
    {
        var at = burst.Paragraph;
        if (at == null) return;
        foreach (var line in with)
            Document.Blocks.InsertBefore(at, MakeParagraph(line));
        Document.Blocks.Remove(at);
        burst.Paragraph = null;
    }

    /// <summary>Redraws one line whose text changed (a burst that grew).</summary>
    public void Update(LogLine line)
    {
        if (line.Paragraph == null) return;
        foreach (var inline in line.Paragraph.Inlines)
        {
            if (inline is Run run) { run.Text = line.Text; break; }
        }
    }

    public void Clear()
    {
        Document.Blocks.Clear();
        SetFollowing(true);
    }

    public void Rebuild(IEnumerable<LogLine> lines)
    {
        Document.Blocks.Clear();
        foreach (var line in lines) Document.Blocks.Add(MakeParagraph(line));
        ScrollIfFollowing();
    }

    /// <summary>The colours changed (light or dark): give every paragraph its colour again.</summary>
    public void RefreshColors()
    {
        foreach (var block in Document.Blocks)
        {
            if (block is not Paragraph { Tag: LogLine line } paragraph) continue;
            foreach (var inline in paragraph.Inlines)
            {
                if (inline is not Run run) continue;
                var brush = Theme.TextBrush(line.Kind);
                if (brush != null) run.Foreground = brush; else run.ClearValue(TextElement.ForegroundProperty);
                break;
            }
        }
    }

    // MARK: Scrolling

    private void OnScroll(object sender, ScrollChangedEventArgs e)
    {
        // Only what the reader does counts: a change of content or window size also scrolls.
        if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) return;
        SetFollowing(e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 2);
    }

    private void SetFollowing(bool following)
    {
        if (Following == following) return;
        Following = following;
        FollowingChanged?.Invoke();
    }

    public void JumpToLatest()
    {
        SetFollowing(true);
        ScrollIfFollowing();
    }

    private void ScrollIfFollowing()
    {
        if (!Following || _scrollQueued) return;
        _scrollQueued = true;
        // After the layout pass that knows the new height; before it the end is the old end.
        Box.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _scrollQueued = false;
            if (Following) Box.ScrollToEnd();
        }));
    }
}
