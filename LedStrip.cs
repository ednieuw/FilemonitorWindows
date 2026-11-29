using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MonitorFolder.Engine;

namespace MonitorFolder;

/// <summary>
/// The eight LEDs of the original, which only blinked at random, now wired up.
///
/// Every file event flashes the next LED in turn, in the colour of the event: white Changed, green
/// Added, red Deleted, blue Renamed, amber Info. A busy folder makes the whole row flicker. The first
/// LED is also a heartbeat: while a folder is being watched and nothing has happened for a moment it
/// blinks slowly; any event takes it over, like the others.
///
/// An LED switches on almost at once and dies away over a quarter of a second, which is what the eye
/// sees from a real LED. It is drawn from the front: a metal bezel, a glass dome with a reflection,
/// and when lit a bright centre and a glow around it.
/// </summary>
public sealed class LedStrip : FrameworkElement
{
    private const int Count = 8;
    private const double LedSize = 13.5;                       // 25% smaller than the first version
    private const double Gap = 9;
    private static readonly TimeSpan HoldLit = TimeSpan.FromMilliseconds(120);
    private const double FadeSeconds = 0.28;
    private const double RiseSeconds = 0.04;
    private static readonly TimeSpan QuietBeforeHeartbeat = TimeSpan.FromSeconds(1.5);

    private readonly double[] _level = new double[Count];   // 0 dark .. 1 lit
    private readonly Color[] _color = new Color[Count];
    private readonly DateTime[] _litUntil = new DateTime[Count];
    private readonly List<(DateTime Due, int Led, Color Color)> _pending = new();
    private readonly DispatcherTimer _tick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly DispatcherTimer _beat = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private DateTime _lastTick = DateTime.UtcNow;
    private DateTime _lastFlash = DateTime.MinValue;
    private bool _heartbeatLit;
    private int _cursor;
    private bool _monitoring;

    public LedStrip()
    {
        for (var i = 0; i < Count; i++) _color[i] = Theme.LedColor(ChangeKind.Added);
        _tick.Tick += (_, _) => Step();
        _beat.Tick += (_, _) => Beat();
        IsVisibleChanged += (_, _) => UpdateTimers();
        Unloaded += (_, _) => { _tick.Stop(); _beat.Stop(); };
    }

    /// <summary>True while a folder is being watched: the first LED then blinks slowly when it is quiet.</summary>
    public bool Monitoring
    {
        get => _monitoring;
        set
        {
            _monitoring = value;
            if (!value) _heartbeatLit = false;
            UpdateTimers();
        }
    }

    private void UpdateTimers()
    {
        if (_monitoring && IsVisible) _beat.Start(); else _beat.Stop();
        EnsureTicking();
    }

    private void EnsureTicking()
    {
        if (_tick.IsEnabled) return;
        _lastTick = DateTime.UtcNow;
        _tick.Start();
    }

    /// <summary>A batch of events: one LED per event, a few tens of milliseconds apart.</summary>
    public void Flash(IReadOnlyList<ChangeKind> kinds)
    {
        if (kinds.Count == 0) return;
        _lastFlash = DateTime.UtcNow;
        _heartbeatLit = false;
        var now = DateTime.UtcNow;
        // A long batch lights each LED at most a few times: the rest would not be seen anyway.
        var shown = Math.Min(kinds.Count, Count * 3);
        for (var i = 0; i < shown; i++)
        {
            var led = (_cursor + i) % Count;
            _pending.Add((now.AddMilliseconds(i * 50), led, Theme.LedColor(kinds[i])));
        }
        _cursor = (_cursor + kinds.Count) % Count;
        EnsureTicking();
    }

    private void Beat()
    {
        if (!_monitoring) return;
        if (DateTime.UtcNow - _lastFlash < QuietBeforeHeartbeat) return;
        _heartbeatLit = !_heartbeatLit;
        if (_heartbeatLit) _color[0] = Theme.LedColor(ChangeKind.Added);
        EnsureTicking();
    }

    private void Step()
    {
        var now = DateTime.UtcNow;
        var dt = Math.Max(0.001, (now - _lastTick).TotalSeconds);
        _lastTick = now;

        for (var p = _pending.Count - 1; p >= 0; p--)
        {
            var item = _pending[p];
            if (item.Due > now) continue;
            _color[item.Led] = item.Color;
            _litUntil[item.Led] = now + HoldLit;
            _pending.RemoveAt(p);
        }

        var busy = _pending.Count > 0 || _heartbeatLit;
        for (var i = 0; i < Count; i++)
        {
            var wantLit = _litUntil[i] > now || (i == 0 && _heartbeatLit);
            if (wantLit) _level[i] = Math.Min(1, _level[i] + dt / RiseSeconds);
            else _level[i] = Math.Max(0, _level[i] - dt / FadeSeconds);
            if (_level[i] > 0) busy = true;
        }
        InvalidateVisual();
        if (!busy) _tick.Stop();
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new Size(Count * LedSize + (Count - 1) * Gap + 16, LedSize + 12);

    protected override void OnRender(DrawingContext dc)
    {
        var left = (ActualWidth - (Count * LedSize + (Count - 1) * Gap)) / 2;
        var middle = ActualHeight / 2;
        for (var i = 0; i < Count; i++)
        {
            var centre = new Point(left + i * (LedSize + Gap) + LedSize / 2, middle);
            DrawLed(dc, centre, _color[i], _level[i]);
        }
    }

    private static Color Mix(Color a, Color b, double wa, double wb)
    {
        var total = wa + wb;
        return Color.FromRgb(
            (byte)((wa * a.R + wb * b.R) / total),
            (byte)((wa * a.G + wb * b.G) / total),
            (byte)((wa * a.B + wb * b.B) / total));
    }

    private static Brush Dome(Color centre, Color mid, Color edge) =>
        new RadialGradientBrush
        {
            GradientOrigin = new Point(0.42, 0.38),
            Center = new Point(0.5, 0.5),
            RadiusX = 0.55,
            RadiusY = 0.55,
            GradientStops =
            {
                new GradientStop(centre, 0),
                new GradientStop(mid, 0.5),
                new GradientStop(edge, 1),
            },
        };

    private static void DrawLed(DrawingContext dc, Point c, Color color, double level)
    {
        var half = LedSize / 2;

        // Glow on the surroundings.
        if (level > 0.02)
        {
            var glow = new RadialGradientBrush(
                Color.FromArgb((byte)(190 * level), color.R, color.G, color.B),
                Color.FromArgb(0, color.R, color.G, color.B));
            dc.DrawEllipse(glow, null, c, LedSize * 0.95, LedSize * 0.95);
        }

        // Bezel.
        var bezel = new LinearGradientBrush(Color.FromRgb(209, 209, 209), Color.FromRgb(71, 71, 71), 90);
        dc.DrawEllipse(bezel, new Pen(new SolidColorBrush(Color.FromArgb(115, 0, 0, 0)), 0.6), c, half, half);

        // Dome, dark: the same colour, switched off.
        var domeRadius = half - 1.5;
        dc.DrawEllipse(Dome(Mix(color, Colors.Black, 1, 1.6), Mix(color, Colors.Black, 1, 3.5), Mix(color, Colors.Black, 1, 8)),
                       null, c, domeRadius, domeRadius);

        // Dome, lit: a hot centre, the colour, a darker edge.
        if (level > 0.01)
        {
            dc.PushOpacity(level);
            dc.DrawEllipse(Dome(Mix(color, Colors.White, 1, 1.2), color, Mix(color, Colors.Black, 2.5, 1)),
                           null, c, domeRadius, domeRadius);
            dc.Pop();
        }

        // Reflection of the room on the glass; brighter when the dome is lit.
        var reflection = new LinearGradientBrush(Color.FromArgb(230, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90);
        dc.PushOpacity(0.32 + 0.38 * level);
        dc.DrawEllipse(reflection, null, new Point(c.X - LedSize * 0.12, c.Y - LedSize * 0.24), LedSize * 0.21, LedSize * 0.13);
        dc.Pop();
    }
}
