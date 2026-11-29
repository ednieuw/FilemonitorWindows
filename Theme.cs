using System;
using System.Windows.Media;
using Microsoft.Win32;
using MonitorFolder.Engine;

namespace MonitorFolder;

/// <summary>
/// The colours of the log. The Windows original used black, dark green, red and dark blue on white;
/// each has a lighter twin for dark mode. Whether Windows is in dark mode is read from the registry
/// (the same setting the Fluent theme follows).
/// </summary>
public static class Theme
{
    /// <summary>"System" (follow Windows), "Light" or "Dark".</summary>
    public static string Mode { get; private set; } = "System";

    public static bool IsDark { get; private set; } = ReadIsDark();

    /// <summary>Applies the chosen appearance to the whole app (Fluent theme, title bars) and the log colours.</summary>
    public static void SetMode(string? mode)
    {
        Mode = mode is "Light" or "Dark" ? mode : "System";
        IsDark = Mode == "Dark" || (Mode == "System" && ReadIsDark());
        var app = System.Windows.Application.Current;
        if (app != null)
            app.ThemeMode = Mode == "Dark" ? System.Windows.ThemeMode.Dark
                          : Mode == "Light" ? System.Windows.ThemeMode.Light
                          : System.Windows.ThemeMode.System;
        Changed?.Invoke();
    }

    /// <summary>Raised on the UI thread when the user switches between light and dark.</summary>
    public static event Action? Changed;

    private static bool _listening;

    /// <summary>Call once, on the UI thread.</summary>
    public static void Listen()
    {
        if (_listening) return;
        _listening = true;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General || Mode != "System") return;
            var dark = ReadIsDark();
            if (dark == IsDark) return;
            IsDark = dark;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => Changed?.Invoke()));
        };
    }

    private static bool ReadIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch
        {
            return false;
        }
    }

    private static SolidColorBrush Make(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static readonly SolidColorBrush AddedLight = Make(0, 100, 0), AddedDark = Make(95, 215, 125);
    private static readonly SolidColorBrush DeletedLight = Make(214, 0, 0), DeletedDark = Make(255, 105, 97);
    private static readonly SolidColorBrush RenamedLight = Make(0, 0, 139), RenamedDark = Make(125, 165, 255);

    private static readonly SolidColorBrush InfoLight = Make(110, 110, 110), InfoDark = Make(165, 165, 165);

    /// <summary>The colour of a kind of event, or null for "the ordinary text colour" (Changed).</summary>
    public static Brush? TextBrush(ChangeKind kind) => kind switch
    {
        ChangeKind.Info => IsDark ? InfoDark : InfoLight,
        ChangeKind.Added => IsDark ? AddedDark : AddedLight,
        ChangeKind.Deleted => IsDark ? DeletedDark : DeletedLight,
        ChangeKind.Renamed => IsDark ? RenamedDark : RenamedLight,
        _ => null,
    };

    // The LED colours (the same on both themes: they glow).
    public static Color LedColor(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => Color.FromRgb(52, 224, 84),
        ChangeKind.Deleted => Color.FromRgb(255, 58, 48),
        ChangeKind.Renamed => Color.FromRgb(70, 140, 255),
        ChangeKind.Info => Color.FromRgb(255, 168, 24),
        _ => Color.FromRgb(238, 244, 255),
    };
}
