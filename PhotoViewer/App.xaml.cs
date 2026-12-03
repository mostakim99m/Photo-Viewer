using Microsoft.UI.Xaml;

namespace PhotoViewer;

public partial class App : Application
{
    private MainWindow? _window;
    private bool _started;

    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            CrashReporter.Report(e.ExceptionObject as Exception, "Unhandled error");

        // A failed background task (e.g. one unreadable photo) is logged, never fatal.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashReporter.Log(e.Exception, "Background task");
            e.SetObserved();
        };

        UnhandledException += (_, e) =>
        {
            if (!_started)
            {
                CrashReporter.Report(e.Exception, "UI error during start");
                return; // can't recover before the window exists
            }
            // After start-up: log it and keep the app running instead of closing it.
            CrashReporter.Report(e.Exception, "UI error (the app kept running)");
            e.Handled = true;
        };

        try
        {
            InitializeComponent();
        }
        catch (Exception ex)
        {
            CrashReporter.Report(ex, "App start (resources)");
            throw;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            // "Open with" / double-click passes the file path as the first argument.
            string? startupFile = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault();

            _window = new MainWindow(startupFile);
            _window.Activate();
            _started = true;
        }
        catch (Exception ex)
        {
            CrashReporter.Report(ex, "Opening the main window");
            Environment.Exit(1);
        }
    }
}
