using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows.Input;

namespace WindowSlu.Models
{
    /// <summary>What Windows did with a hotkey row the last time hotkeys were applied.</summary>
    public enum HotkeyRegistrationState
    {
        /// <summary>Changed in the editor but not applied yet.</summary>
        Pending,
        Registered,
        /// <summary>Windows refused the keys because something else already owns them (Win32 1409).</summary>
        Conflict,
        /// <summary>Windows refused the keys for another reason.</summary>
        Failed,
        /// <summary>No key, or no Ctrl/Alt/Shift/Win modifier.</summary>
        Invalid,
        /// <summary>The row's own checkbox is off.</summary>
        Disabled,
        /// <summary>"Enable global hotkeys" is off, so nothing is registered.</summary>
        Off
    }

    public class HotkeySetting : INotifyPropertyChanged
    {
        public HotkeyAction Action { get; set; }
        [JsonIgnore]
        public string ActionLabel => Action switch
        {
            HotkeyAction.IncreaseOpacity => "Increase opacity",
            HotkeyAction.DecreaseOpacity => "Decrease opacity",
            HotkeyAction.SetOpacity => $"Opacity {Parameter}%",
            HotkeyAction.ToggleTopMost => "Always on top",
            HotkeyAction.ToggleClickThrough => "Click-through",
            HotkeyAction.SetAllTo80 => "All windows to 80%",
            HotkeyAction.ReleaseAllClickThrough => "Restore all clicks",
            HotkeyAction.RestoreDisplaySettings => "Restore displays",
            HotkeyAction.ApplyDisplayPreset => "Apply display preset",
            HotkeyAction.ApplyPreset => "Apply preset",
            _ => Action.ToString()
        };
        private string _keys = string.Empty;
        public string Keys
        {
            get
            {
                if (Key == Key.None) return _keys;
                var parts = new List<string>();
                if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
                if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
                if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
                if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
                parts.Add(Key.ToString());
                return string.Join("+", parts);
            }
            set => _keys = value;
        }
        public int Parameter { get; set; }
        public bool IsEnabled { get; set; } = true;
        public Key Key { get; set; }
        public ModifierKeys Modifiers { get; set; }

        /// <summary>
        /// ApplyPresetアクション用のプリセットID
        /// </summary>
        public string? PresetId { get; set; }

        private HotkeyRegistrationState _registrationState = HotkeyRegistrationState.Pending;
        private string _registrationDetail = "Not applied yet.";

        /// <summary>Runtime only; never saved.</summary>
        [JsonIgnore]
        public HotkeyRegistrationState RegistrationState => _registrationState;

        /// <summary>Short label shown on the Settings row.</summary>
        [JsonIgnore]
        public string RegistrationStatus => _registrationState switch
        {
            HotkeyRegistrationState.Registered => "Registered",
            HotkeyRegistrationState.Conflict => "Conflict",
            HotkeyRegistrationState.Failed => "Failed",
            HotkeyRegistrationState.Invalid => "Invalid",
            HotkeyRegistrationState.Disabled => "Disabled",
            HotkeyRegistrationState.Off => "Off",
            _ => "Not applied"
        };

        /// <summary>Explanation shown under the row and as its tooltip.</summary>
        [JsonIgnore]
        public string RegistrationDetail => _registrationDetail;

        public void SetRegistration(HotkeyRegistrationState state, string detail)
        {
            _registrationState = state;
            _registrationDetail = detail;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RegistrationState)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RegistrationStatus)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RegistrationDetail)));
        }

        /// <summary>Refreshes the key text after the editor changes Key/Modifiers.</summary>
        public void NotifyKeysChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Keys)));

        public event PropertyChangedEventHandler? PropertyChanged;

        public HotkeySetting()
        {
        }

        public HotkeySetting(string keys, HotkeyAction action, int parameter = 0)
        {
            Keys = keys;
            Action = action;
            Parameter = parameter;
        }
    }
}
