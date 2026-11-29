using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonitorFolder.Engine;

namespace MonitorFolder;

/// <summary>What the details panel shows besides the statistics.</summary>
public sealed record InspectorState(
    MonitorState State,
    string? Problem,
    string? Root,
    int ExcludeCount,
    string? LogFileText,
    DateTime? Since);

/// <summary>
/// The panel on the right: what the monitor is doing, totals since it started, a chart of the last
/// hour minute by minute, and where and in what the activity concentrates. Built in code; all text
/// goes through <see cref="Loc"/>.
/// </summary>
public sealed class InspectorPanel : StackPanel
{
    private readonly ActivityChart _chart = new() { Height = 70, Margin = new Thickness(0, 4, 0, 0) };

    public InspectorPanel()
    {
        Margin = new Thickness(14, 10, 14, 10);
    }

    // MARK: Building blocks

    private static TextBlock Heading(string text) => new()
    {
        Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4),
    };

    private static UIElement Row(string label, string value, Brush? valueBrush = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 1, 0, 1) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var name = new TextBlock { Text = label, Opacity = 0.65, Margin = new Thickness(0, 0, 10, 0) };
        var val = new TextBlock
        {
            Text = value, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        if (valueBrush != null) val.Foreground = valueBrush;
        Grid.SetColumn(val, 1);
        grid.Children.Add(name);
        grid.Children.Add(val);
        return grid;
    }

    private static string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);

    private static string Duration(TimeSpan span)
    {
        if (span.TotalMinutes < 1) return Loc.F("{0} seconds", (int)span.TotalSeconds);
        if (span.TotalHours < 1) return Loc.F("{0} minutes", (int)span.TotalMinutes);
        if (span.TotalDays < 1) return Loc.F("{0} h {1} min", (int)span.TotalHours, span.Minutes);
        return Loc.F("{0} d {1} h", (int)span.TotalDays, span.Hours);
    }

    // MARK: Update

    public void Update(ActivityStats? stats, InspectorState info, DateTime now)
    {
        Children.Clear();

        // Status
        Children.Add(Heading(Loc.T("Status")));
        if (info.Root == null)
        {
            Children.Add(new TextBlock { Text = Loc.T("No folder chosen yet."), Opacity = 0.65 });
            return;
        }
        Children.Add(Row(Loc.T("Mode"), Loc.T("Live events")));
        var state = info.State switch
        {
            MonitorState.Watching => Loc.T("Watching"),
            MonitorState.Starting => Loc.T("Starting…"),
            _ => Loc.T("Folder not available"),
        };
        Children.Add(Row(Loc.T("State"), state));
        if (info.Problem != null && info.State == MonitorState.Unavailable)
            Children.Add(new TextBlock { Text = info.Problem, TextWrapping = TextWrapping.Wrap, Opacity = 0.65, Margin = new Thickness(0, 2, 0, 0) });
        if (info.Since != null) Children.Add(Row(Loc.T("Watching for"), Duration(now - info.Since.Value)));
        Children.Add(Row(Loc.T("Excluding"),
            info.ExcludeCount == 0 ? Loc.T("Nothing is excluded.")
            : info.ExcludeCount == 1 ? Loc.T("1 rule") : Loc.F("{0} rules", info.ExcludeCount)));
        if (info.LogFileText != null) Children.Add(Row(Loc.T("Log to File"), info.LogFileText));

        if (stats == null) return;

        // Totals
        Children.Add(Heading(Loc.T("Totals since start")));
        foreach (var kind in ChangeKindExtensions.Counted)
        {
            stats.Totals.TryGetValue(kind, out var count);
            Children.Add(Row(Loc.Kind(kind), N(count), Theme.TextBrush(kind)));
        }
        Children.Add(Row(Loc.T("Events"), N(stats.Total)));

        // Activity
        Children.Add(Heading(Loc.T("Activity")));
        Children.Add(Row(Loc.T("This minute"), N(stats.ThisMinute(now))));
        if (stats.Busiest != null)
            Children.Add(Row(Loc.T("Busiest minute"),
                Loc.F("{0} at {1}", N(stats.Busiest.Count), stats.Busiest.Start.ToString("t", CultureInfo.CurrentCulture))));
        _chart.Show(stats.Minutes, now);
        Children.Add(_chart);
        Children.Add(new TextBlock
        {
            Text = stats.Minutes.Count == 0 ? Loc.F("No activity in the last {0} minutes", 60) : Loc.T("Last hour, per minute"),
            FontSize = 11, Opacity = 0.55, Margin = new Thickness(0, 2, 0, 0),
        });

        AddList(Loc.T("Busiest folders"), stats.TopFolders(5));
        AddList(Loc.T("Types"), stats.TopTypes(5));
    }

    private void AddList(string title, List<ActivityStats.Entry> entries)
    {
        if (entries.Count == 0) return;
        Children.Add(Heading(title));
        var max = entries.Max(e => e.Count);
        foreach (var entry in entries)
        {
            var line = new Grid { Margin = new Thickness(0, 2, 0, 0) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock { Text = entry.Name, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = entry.Name };
            var count = new TextBlock { Text = N(entry.Count), Opacity = 0.65, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(count, 1);
            line.Children.Add(name);
            line.Children.Add(count);
            Children.Add(line);

            // A bar as wide as the share of the busiest one.
            var fraction = Math.Max(0.02, (double)entry.Count / max);
            var bar = new Grid { Height = 3, Margin = new Thickness(0, 1, 0, 0) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fraction, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - fraction + 0.0001, GridUnitType.Star) });
            bar.Children.Add(new Border { Background = SystemColors.HighlightBrush, CornerRadius = new CornerRadius(1.5), Opacity = 0.7 });
            Children.Add(bar);
        }
    }
}

/// <summary>The last 60 minutes as stacked columns, one per minute, newest on the right.</summary>
public sealed class ActivityChart : FrameworkElement
{
    private const int Minutes = 60;
    private List<ActivityStats.Minute> _minutes = new();
    private DateTime _now = DateTime.Now;

    public void Show(IEnumerable<ActivityStats.Minute> minutes, DateTime now)
    {
        _minutes = minutes.ToList();
        _now = now;
        InvalidateVisual();
    }

    private static Color KindColor(ChangeKind kind) =>
        kind == ChangeKind.Changed ? Color.FromRgb(150, 160, 175) : Theme.LedColor(kind);

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        var baseline = new Pen(new SolidColorBrush(Color.FromArgb(70, 128, 128, 128)), 1);
        dc.DrawLine(baseline, new Point(0, height - 0.5), new Point(width, height - 0.5));

        var last = ActivityStats.MinuteStart(_now);
        var max = Math.Max(1, _minutes.Count == 0 ? 1 : _minutes.Max(m => m.Total));
        var slot = width / Minutes;
        foreach (var minute in _minutes)
        {
            var age = (int)Math.Round((last - minute.Start).TotalMinutes);
            if (age < 0 || age >= Minutes) continue;
            var x = (Minutes - 1 - age) * slot;
            var y = height - 1;
            foreach (var kind in ChangeKindExtensions.Counted)
            {
                if (!minute.Counts.TryGetValue(kind, out var count) || count == 0) continue;
                var h = (height - 2) * count / max;
                y -= h;
                dc.DrawRectangle(new SolidColorBrush(KindColor(kind)), null, new Rect(x + 0.5, y, Math.Max(1, slot - 1), h));
            }
        }
    }
}
