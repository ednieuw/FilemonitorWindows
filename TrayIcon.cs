using System;
using System.IO;
using System.Windows;

namespace MonitorFolder;

/// <summary>
/// The icon in the notification area: it lets the app keep watching with the window closed, shows how
/// many events came in since you last looked, and carries the notifications of the alert rules (Windows
/// shows them as toasts). Everything else in the app is WPF; only this icon comes from Windows Forms,
/// which is the one built-in way to get a notification-area icon.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly System.Windows.Forms.ToolStripMenuItem _show;
    private readonly System.Windows.Forms.ToolStripMenuItem _quit;

    public event Action? ShowRequested;
    public event Action? QuitRequested;

    public TrayIcon()
    {
        _show = new System.Windows.Forms.ToolStripMenuItem(Loc.T("Show Window"));
        _quit = new System.Windows.Forms.ToolStripMenuItem(Loc.T("Quit MonitorFolder"));
        _show.Click += (_, _) => ShowRequested?.Invoke();
        _quit.Click += (_, _) => QuitRequested?.Invoke();

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add(_show);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(_quit);

        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "MonitorFolder",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left) ShowRequested?.Invoke();
        };
        _icon.BalloonTipClicked += (_, _) => ShowRequested?.Invoke();
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/MonitorFolder.ico"));
            if (info != null)
            {
                using var stream = info.Stream;
                return new System.Drawing.Icon(stream);
            }
        }
        catch
        {
            // Fall through to the default icon.
        }
        return System.Drawing.SystemIcons.Application;
    }

    /// <summary>The tooltip: how many events came in while the window was out of sight.</summary>
    public void SetUnread(int unread)
    {
        _icon.Text = unread > 0
            ? Truncate(Loc.F("MonitorFolder: {0} new events", unread.ToString("N0")), 120)
            : "MonitorFolder";
    }

    public void Notify(string title, string text, bool warning)
    {
        _icon.BalloonTipTitle = Truncate(title, 60);
        _icon.BalloonTipText = Truncate(text, 250);
        _icon.BalloonTipIcon = warning
            ? System.Windows.Forms.ToolTipIcon.Warning
            : System.Windows.Forms.ToolTipIcon.Info;
        _icon.ShowBalloonTip(8000);
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text.Substring(0, max - 1) + "…";

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
