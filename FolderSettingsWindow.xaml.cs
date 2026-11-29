using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using MonitorFolder.Engine;

namespace MonitorFolder;

/// <summary>
/// The settings of the watched folder (exclude list and alerts) and of logging to a file. Each folder
/// has its own exclude list and alerts: a disk and a NAS want different ones.
/// </summary>
public partial class FolderSettingsWindow : Window
{
    private sealed record Suggestion(string Title, string Note, string[] Rules);

    private static readonly Suggestion[] Suggestions =
    {
        new("Windows system noise",
            "The recycle bin, the system's own folders and files that every disk is full of",
            new[] { "$Recycle.Bin", "System Volume Information", "pagefile.sys", "hiberfil.sys", "swapfile.sys", "DumpStack.log*" }),
        new("Office and Windows leftovers",
            "Lock files and temporary files that appear and vanish while people work on a share",
            new[] { "~$*", ".~lock.*", "Thumbs.db", "desktop.ini", "*.tmp" }),
        new("Mac and NAS leftovers",
            "What Macs and network drives leave on a share",
            new[] { ".DS_Store", "._*", ".AppleDouble", ".Trashes", "@eaDir", "#recycle" }),
        new("Home Assistant",
            "The database, logs and Python packages that change all the time or hold tens of thousands of files",
            new[] { "deps", "__pycache__", "*.pyc", "home-assistant_v2.db*", "home-assistant.log*", ".cloud", "tts" }),
        new("Developer folders",
            "Version control and build output",
            new[] { ".git", "node_modules", "bin", "obj", ".vs" }),
    };

    private readonly AppSettings _app;
    private readonly string? _folder;
    private readonly List<AlertRule> _alerts;
    private bool _loading = true;
    private string? _logFolder;

    /// <summary>What the user made of the folder's settings; valid when the window closed with Done.</summary>
    public FolderSettings Result { get; private set; }

    /// <param name="app">The app settings; the log-to-file options are changed in place on Done.</param>
    /// <param name="folder">The watched folder, or null when none is chosen.</param>
    /// <param name="settings">A copy of the folder's settings to edit.</param>
    /// <param name="logStatus">What the file logger says right now, if anything.</param>
    /// <param name="tab">0 exclude list, 1 alerts, 2 log to file.</param>
    public FolderSettingsWindow(AppSettings app, string? folder, FolderSettings settings, string? logStatus, int tab)
    {
        InitializeComponent();
        _app = app;
        _folder = folder;
        _alerts = settings.Alerts;
        Result = settings;
        Title = "MonitorFolder";

        RulesHelp.Text = Loc.T(@"One rule per line. A name or pattern (Cache, *.tmp, ~$*) matches any file or folder with that name below the watched folder. A path with a slash (Projects\Old, .\photos) is relative to the watched folder; D:\Temp or \\server\share\Trash is an absolute path. Case does not matter.");

        if (folder == null)
        {
            FolderLabel.Text = Loc.T("Choose a folder first.");
            ((TabItem)Tabs.Items[0]).IsEnabled = false;
            ((TabItem)Tabs.Items[1]).IsEnabled = false;
            tab = 2;
        }
        else
        {
            FolderLabel.Text = Loc.F("This list belongs to “{0}”.", folder);
        }

        RulesBox.Text = string.Join(Environment.NewLine, settings.ExcludeList);
        foreach (var s in Suggestions)
        {
            var button = new Button
            {
                Content = Loc.T(s.Title), ToolTip = Loc.T(s.Note), Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 6, 6), Tag = s,
            };
            button.Click += Suggestion_Click;
            SuggestionPanel.Children.Add(button);
        }
        BuildAlertRows();

        LogCheck.IsChecked = app.LogToFile;
        _logFolder = app.LogFolder;
        LogFolderBox.Text = _logFolder ?? "";
        CsvRadio.IsChecked = app.LogFormat == LogFileFormat.Csv;
        TextRadio.IsChecked = app.LogFormat == LogFileFormat.Text;
        LogNote.Text = logStatus ?? Loc.T("Not logging to a file.");

        Tabs.SelectedIndex = Math.Clamp(tab, 0, 2);
        _loading = false;
        UpdateWarning();
    }

    // MARK: Exclude list

    private List<string> Lines() =>
        RulesBox.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    private void AddRules(IEnumerable<string> rules)
    {
        var lines = Lines();
        foreach (var rule in rules)
            if (!lines.Contains(rule, StringComparer.OrdinalIgnoreCase)) lines.Add(rule);
        RulesBox.Text = string.Join(Environment.NewLine, lines);
    }

    private void Suggestion_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is Suggestion s) AddRules(s.Rules);
    }

    private void RulesBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        TemplateDone.Text = "";
        UpdateWarning();
    }

    private void UpdateWarning()
    {
        var covers = _folder != null && new ExcludeRules(Lines()).CoversRoot(_folder);
        CoverWarning.Visibility = covers ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Choose Folder"), InitialDirectory = _folder ?? "" };
        if (dialog.ShowDialog(this) != true) return;
        var chosen = dialog.FolderName.TrimEnd('\\', '/');
        var root = (_folder ?? "").TrimEnd('\\', '/');
        if (root.Length > 0 && chosen.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
            AddRules(new[] { @".\" + chosen.Substring(root.Length + 1) });
        else
            AddRules(new[] { chosen });
    }

    private void UseAsTemplate_Click(object sender, RoutedEventArgs e)
    {
        _app.SetTemplate(new FolderSettings { ExcludeList = Lines() });
        TemplateDone.Text = "✓";
    }

    // MARK: Alerts

    private void BuildAlertRows()
    {
        AlertRows.Children.Clear();
        if (_alerts.Count == 0)
        {
            AlertRows.Children.Add(new TextBlock
            {
                Text = Loc.F("No alerts for “{0}”.", _folder == null ? "" : EventPaths.NameOf(_folder)), Opacity = 0.7,
            });
            return;
        }
        foreach (var rule in _alerts) AlertRows.Children.Add(MakeAlertRow(rule));
    }

    private UIElement MakeAlertRow(AlertRule rule)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var kinds = new WrapPanel();
        foreach (var kind in ChangeKindExtensions.Counted)
        {
            var box = new CheckBox
            {
                Content = Loc.Kind(kind), IsChecked = rule.Kinds.Contains(kind), Margin = new Thickness(0, 0, 14, 0),
            };
            var captured = kind;
            box.Checked += (_, _) => { if (!rule.Kinds.Contains(captured)) rule.Kinds.Add(captured); };
            box.Unchecked += (_, _) => rule.Kinds.Remove(captured);
            kinds.Children.Add(box);
        }
        grid.Children.Add(kinds);

        var remove = new Button { Content = "✕", Padding = new Thickness(8, 2, 8, 2), ToolTip = Loc.T("Remove alert") };
        remove.Click += (_, _) =>
        {
            _alerts.Remove(rule);
            BuildAlertRows();
        };
        Grid.SetColumn(remove, 1);
        grid.Children.Add(remove);

        var text = new TextBox { Text = rule.Text, Margin = new Thickness(0, 8, 0, 0), ToolTip = Loc.T("Only paths containing (optional)") };
        text.TextChanged += (_, _) => rule.Text = text.Text;
        var hint = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        hint.Children.Add(new TextBlock { Text = Loc.T("Only paths containing (optional)"), Opacity = 0.65, FontSize = 11 });
        hint.Children.Add(text);
        Grid.SetRow(hint, 1);
        Grid.SetColumnSpan(hint, 2);
        grid.Children.Add(hint);

        return new Border
        {
            Child = grid,
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, 128, 128, 128)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 8),
        };
    }

    private void AddAlert_Click(object sender, RoutedEventArgs e)
    {
        _alerts.Add(new AlertRule());
        BuildAlertRows();
    }

    // MARK: Log to file

    private void LogFolder_Click(object sender, RoutedEventArgs e) => ChooseLogFolder();

    private bool ChooseLogFolder()
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Choose Folder"), InitialDirectory = _logFolder ?? "" };
        if (dialog.ShowDialog(this) != true) return false;
        _logFolder = dialog.FolderName;
        LogFolderBox.Text = _logFolder;
        return true;
    }

    private void LogControls_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        // Switching it on without a folder: ask for one first, and stay off if none is given.
        if (ReferenceEquals(sender, LogCheck) && LogCheck.IsChecked == true && string.IsNullOrEmpty(_logFolder))
        {
            if (!ChooseLogFolder()) LogCheck.IsChecked = false;
        }
    }

    // MARK: Done

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        Result = new FolderSettings { ExcludeList = Lines(), Alerts = _alerts.Where(a => a.Kinds.Count > 0).ToList() };
        _app.LogToFile = LogCheck.IsChecked == true && !string.IsNullOrEmpty(_logFolder);
        _app.LogFolder = _logFolder;
        _app.LogFormat = TextRadio.IsChecked == true ? LogFileFormat.Text : LogFileFormat.Csv;
        DialogResult = true;
    }
}
