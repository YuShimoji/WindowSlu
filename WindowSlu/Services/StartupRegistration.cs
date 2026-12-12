using System;
using System.IO;
using Microsoft.Win32;

namespace WindowSlu.Services
{
    /// <summary>Where the "start with Windows" command is kept. The registry is the truth, not settings.json.</summary>
    public interface IStartupStore
    {
        string? Read();
        void Write(string command);
        void Delete();
    }

    /// <summary>HKCU\Software\Microsoft\Windows\CurrentVersion\Run, value "WindowSlu" (current user only, no elevation).</summary>
    public sealed class RegistryStartupStore : IStartupStore
    {
        public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string ValueName = "WindowSlu";

        public string? Read()
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(ValueName) as string;
        }

        public void Write(string command)
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            key.SetValue(ValueName, command, RegistryValueKind.String);
        }

        public void Delete()
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>For isolated hosts and tests: never touches the registry.</summary>
    public sealed class MemoryStartupStore : IStartupStore
    {
        public string? Value { get; set; }
        public bool FailWrites { get; set; }
        public string? Read() => Value;
        public void Write(string command) { if (FailWrites) throw new UnauthorizedAccessException("Write refused (test)."); Value = command; }
        public void Delete() { if (FailWrites) throw new UnauthorizedAccessException("Delete refused (test)."); Value = null; }
    }

    public enum StartupState { NotRegistered, Registered, OtherCopy }

    public sealed class StartupRegistration
    {
        public StartupRegistration(IStartupStore store, string? executablePath)
        {
            Store = store;
            ExecutablePath = executablePath;
        }

        public IStartupStore Store { get; }
        public string? ExecutablePath { get; }
        public string? Command => string.IsNullOrEmpty(ExecutablePath) ? null : $"\"{ExecutablePath}\"";

        public StartupState State
        {
            get
            {
                string? value;
                try { value = Store.Read(); } catch { return StartupState.NotRegistered; }
                if (string.IsNullOrWhiteSpace(value)) return StartupState.NotRegistered;
                return PathOf(value) is string path && ExecutablePath != null
                    && string.Equals(Path.GetFullPath(path), Path.GetFullPath(ExecutablePath), StringComparison.OrdinalIgnoreCase)
                    ? StartupState.Registered : StartupState.OtherCopy;
            }
        }

        /// <summary>The executable a stored command starts ("\"C:\...\WindowSlu.exe\" --args" or an unquoted path).</summary>
        public static string? PathOf(string command)
        {
            command = command.Trim();
            if (command.StartsWith('"')) { int end = command.IndexOf('"', 1); return end > 1 ? command[1..end] : null; }
            int exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            return exe > 0 ? command[..(exe + 4)] : command;
        }

        public string Describe() => State switch
        {
            StartupState.Registered => "Starts with Windows for this user (this copy).",
            StartupState.OtherCopy => $"Registered for another copy: {SafeRead()}. Turn on to use this copy instead.",
            _ => "Does not start with Windows."
        };

        private string SafeRead() { try { return Store.Read() ?? ""; } catch { return ""; } }

        /// <summary>Registers this executable or removes the registration. Returns the result to show.</summary>
        public bool SetEnabled(bool enabled, out string message)
        {
            try
            {
                if (enabled)
                {
                    if (Command == null) { message = "Cannot find this program's path; start with Windows was not changed."; return false; }
                    Store.Write(Command);
                }
                else Store.Delete();
            }
            catch (Exception ex)
            {
                message = $"Could not change start with Windows: {ex.Message}";
                return false;
            }
            message = enabled ? "Start with Windows: on (this copy)." : "Start with Windows: off.";
            return (State == StartupState.Registered) == enabled;
        }
    }
}
