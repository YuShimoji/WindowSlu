using System;
using System.Linq;
using System.Windows;
using Microsoft.Win32;

namespace WindowSlu.Services
{
    /// <summary>The palette that is actually loaded.</summary>
    public enum Theme { Light, Dark }

    /// <summary>The user's choice. Only <see cref="System"/> follows Windows.</summary>
    public enum ThemePreference { System, Light, Dark }

    /// <summary>
    /// The single owner of the application's theme: resolves the saved mode,
    /// swaps the palette dictionary and decides whether Windows changes apply.
    /// </summary>
    public sealed class ThemeService
    {
        private const string LightThemeUri = "/WindowSlu;component/Themes/LightTheme.xaml";
        private const string DarkThemeUri = "/WindowSlu;component/Themes/DarkTheme.xaml";
        private readonly Func<ResourceDictionary?> _resources;

        public ThemeService(Func<ResourceDictionary?>? resources = null, Func<Theme>? readSystemTheme = null)
        {
            _resources = resources ?? (() => Application.Current?.Resources);
            ReadSystemTheme = readSystemTheme ?? ReadWindowsAppTheme;
        }

        /// <summary>Reads the Windows app theme. Replaceable so tests never depend on the machine's setting.</summary>
        public Func<Theme> ReadSystemTheme { get; set; }

        public ThemePreference Mode { get; private set; } = ThemePreference.System;
        public Theme EffectiveTheme { get; private set; } = Theme.Dark;

        /// <summary>Raised after the mode or the loaded palette changes.</summary>
        public event EventHandler? ThemeChanged;

        /// <summary>Reads "System", "Light" or "Dark" (case-insensitive). Older files saved only Light/Dark.</summary>
        public static ThemePreference ParseMode(string? saved) =>
            Enum.TryParse<ThemePreference>(saved?.Trim(), true, out var mode) && Enum.IsDefined(mode) ? mode : ThemePreference.System;

        public void SetMode(ThemePreference mode)
        {
            Mode = mode;
            Apply(Resolve(mode));
        }

        /// <summary>Called when Windows reports a preference change; ignored unless the mode is System.</summary>
        public bool OnSystemPreferenceChanged()
        {
            if (Mode != ThemePreference.System) return false;
            Apply(Resolve(ThemePreference.System));
            return true;
        }

        /// <summary>Explicitly switches to the opposite of the palette that is shown now.</summary>
        public void ToggleExplicit() => SetMode(EffectiveTheme == Theme.Dark ? ThemePreference.Light : ThemePreference.Dark);

        public string Describe() => Mode == ThemePreference.System ? $"System ({EffectiveTheme})" : Mode.ToString();

        private Theme Resolve(ThemePreference mode) => mode switch
        {
            ThemePreference.Light => Theme.Light,
            ThemePreference.Dark => Theme.Dark,
            _ => SafeReadSystemTheme()
        };

        private Theme SafeReadSystemTheme()
        {
            try { return ReadSystemTheme(); }
            catch (Exception ex)
            {
                LoggingService.LogError($"Could not read the Windows theme; using Dark. {ex.Message}");
                return Theme.Dark;
            }
        }

        private void Apply(Theme theme)
        {
            EffectiveTheme = theme;
            var resources = _resources();
            if (resources != null)
            {
                // Replace only the palette so other merged dictionaries survive.
                foreach (var old in resources.MergedDictionaries.Where(IsPalette).ToList()) resources.MergedDictionaries.Remove(old);
                resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri(theme == Theme.Light ? LightThemeUri : DarkThemeUri, UriKind.Relative)
                });
            }
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }

        private static bool IsPalette(ResourceDictionary dictionary) =>
            dictionary.Source != null && (dictionary.Source.OriginalString.EndsWith("LightTheme.xaml", StringComparison.OrdinalIgnoreCase)
                || dictionary.Source.OriginalString.EndsWith("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase));

        private static Theme ReadWindowsAppTheme()
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0 ? Theme.Dark : Theme.Light;
        }
    }
}
