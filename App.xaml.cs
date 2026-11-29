using System;
using System.Windows;

namespace MonitorFolder;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // A mistake in the code must not make the app vanish without a word.
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "MonitorFolder", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        // The first argument is the folder to watch, as in the original: MonitorFolder.exe D:\Data
        new MainWindow(e.Args).Show();
    }
}
