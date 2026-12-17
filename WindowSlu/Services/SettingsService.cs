using System.IO;
using WindowSlu.Models;

namespace WindowSlu.Services;

public class SettingsService
{
    private readonly string _settingsFilePath;
    public ApplicationSettings Settings { get; private set; }
    public string? LastError { get; private set; }

    public SettingsService(string? settingsFilePath = null)
    {
        _settingsFilePath = settingsFilePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WindowSlu", "settings.json");
        Settings = JsonFileStore.Load<ApplicationSettings>(_settingsFilePath, out var error) ?? new ApplicationSettings();
        LastError = error;
        Settings.HotkeySettings ??= new();
        var missing = ApplicationSettings.CreateDefaultHotkeys()
            .Where(defaultKey => !Settings.HotkeySettings.Any(key => key.Action == defaultKey.Action)).ToList();
        Settings.HotkeySettings.AddRange(missing);
        // Rows for actions added in later versions are appended in memory; the file is rewritten only by a real save.
        if (error == null && !File.Exists(_settingsFilePath)) SaveSettings();
    }

    // Only Save Hotkeys commits the editable key assignments, including the global switch.
    public bool SavePreferences()
    {
        var saved = JsonFileStore.Load<ApplicationSettings>(_settingsFilePath, out var error);
        if (error != null) { LastError = error; return false; }
        return Save(Settings.WithSavedHotkeys(saved ?? new ApplicationSettings()));
    }

    public bool SaveSettings() => Save(Settings);

    private bool Save(ApplicationSettings data)
    {
        bool saved = JsonFileStore.Save(_settingsFilePath, data, out var error);
        LastError = error;
        return saved;
    }
}
