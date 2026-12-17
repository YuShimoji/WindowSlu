using System;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using WindowSlu.Services;

namespace WindowSlu
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : System.Windows.Application
    {
        private readonly bool _showMainWindowOnStartup;

        static App()
        {
            // SelectionTextBrush requires selection behind text, rather than an opaque adorner over it.
            AppContext.SetSwitch("Switch.System.Windows.Controls.Text.UseAdornerForTextboxSelectionRendering", false);
        }

        public App() : this(true) { }

        /// <param name="showMainWindowOnStartup">
        /// False for an isolated host (tests): WPF raises Startup as soon as the dispatcher runs,
        /// and the normal main window would load the user's profile and install system hooks.
        /// </param>
        public App(bool showMainWindowOnStartup)
        {
            _showMainWindowOnStartup = showMainWindowOnStartup;
            DispatcherUnhandledException += App_DispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            Exit += (s, e) => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }

        /// <summary>The only theme owner: title bar, Settings and Windows changes all go through it.</summary>
        public ThemeService Themes { get; } = new ThemeService();

        private SingleInstanceService? _instance;

        /// <summary>What a launch should do, from its command line.</summary>
        public enum LaunchRequest { Start, ExitRunningCopy }

        public static LaunchRequest ParseArguments(string[] args) =>
            args.Any(a => string.Equals(a, "--exit", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "/exit", StringComparison.OrdinalIgnoreCase))
                ? LaunchRequest.ExitRunningCopy : LaunchRequest.Start;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            if (!_showMainWindowOnStartup) return; // isolated hosts (tests) never take the single-instance lock

            if (ParseArguments(e.Args) == LaunchRequest.ExitRunningCopy)
            {
                // Used by scripts/Install-WindowSlu.ps1 before it replaces the executable.
                bool sent = SingleInstanceService.SignalExit();
                LoggingService.LogInfo(sent ? "--exit: asked the running WindowSlu to exit." : "--exit: no running WindowSlu answered.");
                Shutdown(sent ? 0 : 1);
                return;
            }

            _instance = SingleInstanceService.TryAcquire();
            if (_instance == null)
            {
                // Already running (for example in the tray): bring that copy forward instead of starting a second one.
                LoggingService.LogInfo("WindowSlu is already running; asked it to show its window.");
                SingleInstanceService.SignalShow();
                Shutdown();
                return;
            }
            Exit += (s, args) => _instance?.Dispose();

            // MainWindow applies the saved theme mode before it is shown.
            LoggingService.LogInfo($"Starting WindowSlu (PID {Environment.ProcessId}): {Environment.ProcessPath}");
            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            _instance.ShowRequested += () => Dispatcher.BeginInvoke(new Action(mainWindow.ShowFromAnotherLaunch));
            _instance.ExitRequested += () => Dispatcher.BeginInvoke(new Action(mainWindow.ExitApplication));
            mainWindow.Show();
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General) return;
            // SystemEvents calls back on its own thread; only the System mode follows Windows.
            Dispatcher.BeginInvoke(new Action(() => Themes.OnSystemPreferenceChanged()));
        }

        /// <summary>Short user-facing text; the stack trace goes to the log only.</summary>
        public static string BuildErrorSummary(Exception? exception, object? rawError, bool critical, string logFilePath)
        {
            string what = exception == null
                ? (rawError?.ToString() ?? "Unknown error")
                : $"{exception.GetType().Name}: {FirstLine(exception.Message)}";
            string outcome = critical
                ? "WindowSlu hit a critical error and may close."
                : "WindowSlu hit an unexpected error. The current operation was cancelled; you can keep using the app.";
            return $"{outcome}{Environment.NewLine}{Environment.NewLine}{what}{Environment.NewLine}{Environment.NewLine}"
                + $"Details (including the stack trace) were written to the log:{Environment.NewLine}{logFilePath}";
        }

        /// <summary>Logs the full exception and returns the summary shown to the user.</summary>
        public static string ReportUnhandledError(Exception? exception, object? rawError, bool critical)
        {
            string kind = critical ? "Critical unhandled exception" : "Unhandled UI exception";
            LoggingService.LogError($"{kind}: {exception?.ToString() ?? rawError?.ToString() ?? "Unknown error"}");
            return BuildErrorSummary(exception, rawError, critical, LoggingService.LogFilePath);
        }

        private static string FirstLine(string message)
        {
            var line = (message ?? string.Empty).Split('\n')[0].Trim();
            return line.Length <= 300 ? line : line[..300] + "…";
        }

        private void App_DispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            string summary = ReportUnhandledError(e.Exception, null, critical: false);
            MessageBox.Show(summary, "WindowSlu error", MessageBoxButton.OK, MessageBoxImage.Error);
            // Keep the app alive; the details are in the log.
            e.Handled = true;
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            string summary = ReportUnhandledError(e.ExceptionObject as Exception, e.ExceptionObject, critical: true);
            MessageBox.Show(summary, "WindowSlu critical error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
