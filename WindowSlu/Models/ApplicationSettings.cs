using System.Text.Json.Serialization;
using System.Collections.Generic;
using WindowSlu.Models;
using System.Windows.Input;

namespace WindowSlu.Models
{
    public class ApplicationSettings
    {
        internal ApplicationSettings WithSavedHotkeys(ApplicationSettings saved)
        {
            var copy = (ApplicationSettings)MemberwiseClone();
            copy.HotkeysEnabled = saved.HotkeysEnabled;
            copy.HotkeySettings = saved.HotkeySettings;
            return copy;
        }

        /// <summary>"System", "Light" or "Dark". Older files contain only "Light"/"Dark" and keep that choice.</summary>
        [JsonPropertyName("theme")]
        public string Theme { get; set; } = "System";

        [JsonPropertyName("window_left")]
        public double WindowLeft { get; set; } = 100;

        [JsonPropertyName("window_top")]
        public double WindowTop { get; set; } = 100;

        [JsonPropertyName("window_width")]
        public double WindowWidth { get; set; } = 525;

        [JsonPropertyName("window_height")]
        public double WindowHeight { get; set; } = 600;

        [JsonPropertyName("bulk_opacity_percent")]
        public int BulkOpacityPercent { get; set; } = 80;

        [JsonPropertyName("mouse_wheel_opacity_enabled")]
        public bool MouseWheelOpacityEnabled { get; set; } = true;

        [JsonPropertyName("hotkeys_enabled")]
        public bool HotkeysEnabled { get; set; } = false;

        [JsonPropertyName("pointer_menu_enabled")]
        public bool PointerMenuEnabled { get; set; } = true;

        [JsonPropertyName("pointer_menu_stays_open")]
        public bool PointerMenuStaysOpen { get; set; }

        [JsonPropertyName("saved_positions")]
        public Dictionary<string, WindowLayoutEntry> SavedPositions { get; set; } = new();

        [JsonPropertyName("linked_drag_enabled")]
        public bool LinkedDragEnabled { get; set; } = true;

        /// <summary>The close button (×) hides WindowSlu to the tray instead of exiting. Off keeps the original behavior.</summary>
        [JsonPropertyName("close_to_tray")]
        public bool CloseToTray { get; set; } = false;

        /// <summary>Every launch starts hidden in the tray.</summary>
        [JsonPropertyName("start_minimized")]
        public bool StartMinimized { get; set; } = false;

        /// <summary>
        /// Defaults use Ctrl+Alt+Shift: Ctrl+Alt+arrows are taken by graphics-driver screen rotation on many PCs.
        /// Only new profiles and "Reset to Defaults" use them; saved assignments are loaded unchanged.
        /// </summary>
        public static List<HotkeySetting> CreateDefaultHotkeys()
        {
            const ModifierKeys Combo = ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift;
            return new List<HotkeySetting>
            {
                new HotkeySetting { Action = HotkeyAction.IncreaseOpacity,   Key = Key.Up,   Modifiers = Combo, Parameter = 5,  IsEnabled = true },
                new HotkeySetting { Action = HotkeyAction.DecreaseOpacity,   Key = Key.Down, Modifiers = Combo, Parameter = 5,  IsEnabled = true },
                new HotkeySetting { Action = HotkeyAction.ToggleTopMost,     Key = Key.T,    Modifiers = Combo, Parameter = 0,  IsEnabled = true },
                new HotkeySetting { Action = HotkeyAction.ToggleClickThrough,Key = Key.C,    Modifiers = Combo, Parameter = 0,  IsEnabled = true },
                new HotkeySetting { Action = HotkeyAction.SetAllTo80,        Key = Key.A,    Modifiers = Combo, Parameter = 80, IsEnabled = true },
                // Emergency release; existing profiles get this row appended once, their other rows stay as saved.
                new HotkeySetting { Action = HotkeyAction.ReleaseAllClickThrough, Key = Key.Escape, Modifiers = Combo, Parameter = 0, IsEnabled = true },
                // Display presets: back to the settings before the latest one (appended like the emergency release).
                new HotkeySetting { Action = HotkeyAction.RestoreDisplaySettings, Key = Key.R, Modifiers = Combo, Parameter = 0, IsEnabled = true }
            };
        }

        [JsonPropertyName("hotkey_settings")]
        public List<HotkeySetting> HotkeySettings { get; set; } = CreateDefaultHotkeys();
    }
}
