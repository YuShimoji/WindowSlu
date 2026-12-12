using System.IO;
using System.Runtime.CompilerServices;
using WindowSlu.Services;

namespace WindowSlu.Tests;

/// <summary>Keeps every test away from the user's %APPDATA%\WindowSlu profile, including its log.</summary>
internal static class TestIsolation
{
    public static string LogDirectory { get; } = Path.Combine(Path.GetTempPath(), "WindowSlu.TestLogs", Environment.ProcessId.ToString());

    [ModuleInitializer]
    internal static void RedirectLogging() => LoggingService.Configure(LogDirectory);

    /// <summary>Shows an explicit palette through the app's single theme owner.</summary>
    public static void UseTheme(this App app, Theme theme) =>
        app.Themes.SetMode(theme == Theme.Light ? ThemePreference.Light : ThemePreference.Dark);
}
