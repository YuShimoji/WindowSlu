using System.IO;
using System.Windows.Input;
using WindowSlu.Models;
using WindowSlu.Services;

namespace WindowSlu.Tests;

/// <summary>Theme ownership, hotkey status, group size inputs and error reporting (development plan Phase 1).</summary>
public sealed class ReliabilityBasicsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WindowSlu.ReliabilityTests", Guid.NewGuid().ToString("N"));
    private string FilePath(string name) { Directory.CreateDirectory(_directory); return Path.Combine(_directory, name); }

    [Theory]
    [InlineData("Dark", ThemePreference.Dark)]
    [InlineData("Light", ThemePreference.Light)]
    [InlineData("System", ThemePreference.System)]
    [InlineData("dark", ThemePreference.Dark)]
    [InlineData(null, ThemePreference.System)]
    [InlineData("Blue", ThemePreference.System)]
    [InlineData("7", ThemePreference.System)]
    public void SavedThemeValuesFromOlderAndNewerFilesAreRead(string? saved, ThemePreference expected) =>
        Assert.Equal(expected, ThemeService.ParseMode(saved));

    [Fact]
    public void OnlySystemModeFollowsWindowsThemeChanges()
    {
        var system = Theme.Dark;
        var themes = new ThemeService(() => null, () => system);
        int changes = 0; themes.ThemeChanged += (_, _) => changes++;

        themes.SetMode(ThemePreference.Light);
        system = Theme.Light; system = Theme.Dark;
        Assert.False(themes.OnSystemPreferenceChanged());
        Assert.Equal(Theme.Light, themes.EffectiveTheme);

        themes.SetMode(ThemePreference.System);
        Assert.Equal(Theme.Dark, themes.EffectiveTheme);
        system = Theme.Light;
        Assert.True(themes.OnSystemPreferenceChanged());
        Assert.Equal(Theme.Light, themes.EffectiveTheme);

        themes.ToggleExplicit(); // the title-bar toggle leaves System for an explicit choice
        Assert.Equal(ThemePreference.Dark, themes.Mode);
        system = Theme.Light;
        Assert.False(themes.OnSystemPreferenceChanged());
        Assert.Equal(Theme.Dark, themes.EffectiveTheme);
        Assert.Equal(4, changes);
    }

    [Fact]
    public void UnreadableWindowsThemeFallsBackToDark()
    {
        var themes = new ThemeService(() => null, () => throw new UnauthorizedAccessException("denied"));
        themes.SetMode(ThemePreference.System);
        Assert.Equal(Theme.Dark, themes.EffectiveTheme);
    }

    [Fact]
    public void NewProfilesFollowSystemAndLegacyThemeAndHotkeysAreKeptVerbatim()
    {
        Assert.Equal("System", new SettingsService(FilePath("new.json")).Settings.Theme);

        string legacy = FilePath("legacy.json");
        File.WriteAllText(legacy, """
            { "theme": "Light", "hotkeys_enabled": true, "hotkey_settings": [
              { "Action": 2, "Keys": "Ctrl+Alt+Up", "Parameter": 5, "IsEnabled": true, "Key": 24, "Modifiers": 3 },
              { "Action": 3, "Keys": "Ctrl+Alt+Down", "Parameter": 5, "IsEnabled": true, "Key": 26, "Modifiers": 3 },
              { "Action": 4, "Keys": "Ctrl+Alt+T", "Parameter": 0, "IsEnabled": true, "Key": 63, "Modifiers": 3 },
              { "Action": 5, "Keys": "Ctrl+Alt+C", "Parameter": 0, "IsEnabled": true, "Key": 46, "Modifiers": 3 },
              { "Action": 6, "Keys": "Ctrl+Alt+Shift+A", "Parameter": 80, "IsEnabled": true, "Key": 44, "Modifiers": 7 } ] }
            """);
        string before = File.ReadAllText(legacy);
        var settings = new SettingsService(legacy);

        Assert.Equal("Light", settings.Settings.Theme);
        Assert.Equal(ThemePreference.Light, ThemeService.ParseMode(settings.Settings.Theme));
        // Saved rows stay as they are; the emergency release row added later is appended in memory only.
        Assert.Equal(new[] { "Ctrl+Alt+Up", "Ctrl+Alt+Down", "Ctrl+Alt+T", "Ctrl+Alt+C", "Ctrl+Alt+Shift+A", "Ctrl+Alt+Shift+Escape", "Ctrl+Alt+Shift+R" }, settings.Settings.HotkeySettings.Select(h => h.Keys));
        Assert.Equal(before, File.ReadAllText(legacy)); // loading never rewrites saved assignments
    }

    [Fact]
    public void DefaultHotkeysAvoidCtrlAltOnlyCombinations()
    {
        var defaults = ApplicationSettings.CreateDefaultHotkeys();
        Assert.Equal(new[] { HotkeyAction.IncreaseOpacity, HotkeyAction.DecreaseOpacity, HotkeyAction.ToggleTopMost, HotkeyAction.ToggleClickThrough, HotkeyAction.SetAllTo80, HotkeyAction.ReleaseAllClickThrough, HotkeyAction.RestoreDisplaySettings },
            defaults.Select(h => h.Action));
        Assert.All(defaults, h => Assert.Equal(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, h.Modifiers));
        Assert.Equal(defaults.Count, defaults.Select(h => h.Key).Distinct().Count());
        Assert.Equal("Ctrl+Alt+Shift+Up", defaults[0].Keys);
        Assert.NotSame(defaults[0], ApplicationSettings.CreateDefaultHotkeys()[0]); // Reset never shares rows
    }

    [Fact]
    public void EachHotkeyRowReportsRegisteredConflictFailedInvalidDisabledOrOff()
    {
        var settings = new SettingsService(FilePath("settings.json"));
        var rows = settings.Settings.HotkeySettings;
        HotkeyService.MarkGloballyOff(rows);
        Assert.All(rows, r => Assert.Equal(HotkeyRegistrationState.Off, r.RegistrationState));

        rows[2].IsEnabled = false;                                   // ToggleTopMost
        rows[3].Modifiers = ModifierKeys.None;                       // ToggleClickThrough: invalid
        rows.Add(new HotkeySetting { Action = HotkeyAction.SetOpacity, Key = Key.A, Modifiers = rows[4].Modifiers, Parameter = 50 }); // same keys as SetAllTo80
        var platform = new ScriptedPlatform();
        platform.Errors[(uint)KeyInterop.VirtualKeyFromKey(Key.Up)] = 1409;
        platform.Errors[(uint)KeyInterop.VirtualKeyFromKey(Key.Down)] = 5;
        using var service = new HotkeyService(IntPtr.Zero, settings, null, platform);

        Assert.Equal(HotkeyRegistrationState.Conflict, rows[0].RegistrationState);
        Assert.Contains("1409", rows[0].RegistrationDetail);
        Assert.Equal(HotkeyRegistrationState.Failed, rows[1].RegistrationState);
        Assert.Contains("Win32 5", rows[1].RegistrationDetail);
        Assert.Equal(HotkeyRegistrationState.Disabled, rows[2].RegistrationState);
        Assert.Equal(HotkeyRegistrationState.Invalid, rows[3].RegistrationState);
        Assert.Equal(HotkeyRegistrationState.Registered, rows[4].RegistrationState);
        Assert.Equal(HotkeyRegistrationState.Registered, rows[5].RegistrationState); // ReleaseAllClickThrough
        Assert.Equal(HotkeyRegistrationState.Registered, rows[6].RegistrationState); // RestoreDisplaySettings
        Assert.Equal(HotkeyRegistrationState.Conflict, rows[7].RegistrationState);
        Assert.Contains("SetAllTo80", rows[7].RegistrationDetail);
        Assert.Equal(3, platform.Active.Count); // only the valid, free rows are held
        Assert.Equal(3, service.LastRegistrationErrors.Count);

        platform.Errors.Clear();
        service.ReloadSettings();
        Assert.Equal(HotkeyRegistrationState.Registered, rows[0].RegistrationState);
        Assert.Equal("Registered", rows[0].RegistrationStatus);
    }

    [Fact]
    public void RegistrationStatusIsNotSaved()
    {
        var settings = new SettingsService(FilePath("status.json"));
        settings.Settings.HotkeySettings[0].SetRegistration(HotkeyRegistrationState.Conflict, "probe");
        Assert.True(settings.SaveSettings());
        string json = File.ReadAllText(FilePath("status.json"));
        Assert.DoesNotContain("Registration", json);
        Assert.DoesNotContain("probe", json);
    }

    [Fact]
    public void GroupSizeInputsStartFromActualSizeAndKeepTypedValues()
    {
        var group = new WindowGroup();
        Assert.Equal(string.Empty, group.SizeWidthText);
        var first = new WindowInfo { Title = "first", Width = 1024, Height = 700 };
        var second = new WindowInfo { Title = "second", Width = 640, Height = 480 };
        group.Windows.Add(first); group.Windows.Add(second);
        Assert.Equal(("1024", "700"), (group.SizeWidthText, group.SizeHeightText));
        Assert.Equal("Actual size: mixed 640–1024 × 480–700 px; inputs start from 'first'", group.SizeSummary);

        first.Width = 1100; // the polling refresh keeps untouched inputs on the actual size
        Assert.Equal("1100", group.SizeWidthText);
        group.SizeWidthText = "900"; // typed by the user
        Assert.True(group.IsSizeEdited);
        first.Width = 1200;
        Assert.Equal("900", group.SizeWidthText);
        Assert.Contains("1200", group.SizeSummary);

        first.Width = 900; first.Height = 480; second.Width = 900;
        group.SyncSizeInputs(force: true); // after Apply the inputs show what the windows became
        Assert.False(group.IsSizeEdited);
        Assert.Equal(("900", "480"), (group.SizeWidthText, group.SizeHeightText));
        Assert.Equal("Actual size: 900 × 480 px", group.SizeSummary);
    }

    [Fact]
    public void ErrorDialogShowsSummaryAndLogPathWhileTheLogKeepsTheStackTrace()
    {
        Exception error;
        try { ThrowNested(); throw new InvalidOperationException("unreachable"); }
        catch (Exception ex) { error = ex; }

        string summary = App.ReportUnhandledError(error, null, critical: false);

        Assert.Contains("InvalidOperationException: Layout entry is broken.", summary);
        Assert.Contains(LoggingService.LogFilePath, summary);
        Assert.DoesNotContain(" at ", summary);
        Assert.DoesNotContain("second line", summary);
        Assert.StartsWith(TestIsolation.LogDirectory, LoggingService.LogFilePath);
        string log = File.ReadAllText(LoggingService.LogFilePath);
        Assert.Contains("Unhandled UI exception: System.InvalidOperationException: Layout entry is broken.", log);
        Assert.Contains(nameof(ThrowNested), log); // the stack trace is in the log

        string critical = App.BuildErrorSummary(null, "raw failure", critical: true, @"C:\logs\today.txt");
        Assert.Contains("critical", critical);
        Assert.Contains("raw failure", critical);
        Assert.EndsWith(@"C:\logs\today.txt", critical);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void ThrowNested() => throw new InvalidOperationException("Layout entry is broken.\nsecond line");

    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }

    private sealed class ScriptedPlatform : IHotkeyPlatform
    {
        private int _lastError;
        public Dictionary<uint, int> Errors { get; } = new();
        public Dictionary<int, uint> Active { get; } = new();
        public bool RegisterHotKey(IntPtr windowHandle, int id, uint modifiers, uint virtualKey)
        {
            if (Errors.TryGetValue(virtualKey, out _lastError)) return false;
            Active[id] = virtualKey; return true;
        }
        public bool UnregisterHotKey(IntPtr windowHandle, int id) => Active.Remove(id);
        public int GetLastError() => _lastError;
    }
}
