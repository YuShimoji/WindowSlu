using System;
using System.IO;

namespace WindowSlu.Services
{
    public static class LoggingService
    {
        private static readonly object _lock = new object();
        private static string _logDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WindowSlu", "Logs");

        /// <summary>Folder of the daily log files (%APPDATA%\WindowSlu\Logs unless redirected).</summary>
        public static string LogDirectory { get { lock (_lock) return _logDirectory; } }

        /// <summary>Today's log file. The folder is created on the first write.</summary>
        public static string LogFilePath => Path.Combine(LogDirectory, $"log_{DateTime.Now:yyyyMMdd}.txt");

        /// <summary>Redirects logging, e.g. so tests never write into the user's profile.</summary>
        public static void Configure(string logDirectory)
        {
            if (string.IsNullOrWhiteSpace(logDirectory)) throw new ArgumentException("A log directory is required.", nameof(logDirectory));
            lock (_lock) _logDirectory = Path.GetFullPath(logDirectory);
        }

        private static void WriteLine(string level, string message)
        {
            lock (_lock)
            {
                try
                {
                    Directory.CreateDirectory(_logDirectory);
                    using var writer = new StreamWriter(Path.Combine(_logDirectory, $"log_{DateTime.Now:yyyyMMdd}.txt"), true);
                    writer.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}");
                }
                catch (Exception)
                {
                    // Logging must never become the failure.
                }
            }
        }

        public static void LogInfo(string message) => WriteLine("INFO", message);

        public static void LogError(string message) => WriteLine("ERROR", message);
    }
}
