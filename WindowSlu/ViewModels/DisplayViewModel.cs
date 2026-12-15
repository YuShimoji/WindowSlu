using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using WindowSlu.Models;
using WindowSlu.Services;

namespace WindowSlu.ViewModels
{
    /// <summary>State of the Display tab: the connected displays, the saved display presets and the editor of the selected one.</summary>
    public sealed class DisplayViewModel : INotifyPropertyChanged
    {
        private DisplayPreset? _selectedPreset;
        private string _displaysStatus = string.Empty;

        public DisplayViewModel(IDisplayPlatform platform, string? dataDirectory)
        {
            Service = new DisplayService(platform, dataDirectory == null ? null : System.IO.Path.Combine(dataDirectory, "display-restore.json"));
            Store = new DisplayPresetService(dataDirectory == null ? null : System.IO.Path.Combine(dataDirectory, "display-presets.json"));
            RefreshDisplays();
        }

        public DisplayService Service { get; }
        public DisplayPresetService Store { get; }
        public ObservableCollection<DisplayInfo> Displays { get; } = new();
        public ObservableCollection<DisplayEntryEditor> EntryEditors { get; } = new();

        public string DisplaysStatus { get => _displaysStatus; private set => Set(ref _displaysStatus, value); }

        public DisplayPreset? SelectedPreset
        {
            get => _selectedPreset;
            set { if (Set(ref _selectedPreset, value)) { RebuildEditors(); OnPropertyChanged(nameof(HasSelectedPreset)); } }
        }

        public bool HasSelectedPreset => _selectedPreset != null;

        public bool CanRestore => Service.CanRestore;
        public string RestoreDescription => Service.Snapshot is { } snapshot && Service.CanRestore
            ? $"Restore previous (before '{snapshot.PresetName}', {snapshot.SavedAt:HH:mm})"
            : "Restore previous (nothing saved yet)";

        /// <summary>Raised when an editor changed the selected preset; the window saves it.</summary>
        public event EventHandler? PresetEdited;

        public void RefreshDisplays()
        {
            var displays = Service.GetDisplays();
            Displays.Clear();
            foreach (var display in displays) Displays.Add(display);
            DisplaysStatus = Service.LastError
                ?? (displays.Count == 0 ? "No displays were reported." : $"{displays.Count} active display{(displays.Count == 1 ? "" : "s")}. Values are read from Windows.");
            RebuildEditors();
            NotifyRestore();
        }

        public void NotifyRestore()
        {
            OnPropertyChanged(nameof(CanRestore));
            OnPropertyChanged(nameof(RestoreDescription));
        }

        public void RebuildEditors()
        {
            foreach (var editor in EntryEditors) editor.Edited -= EditorEdited;
            EntryEditors.Clear();
            if (_selectedPreset == null) return;
            foreach (var entry in _selectedPreset.Entries)
            {
                var editor = new DisplayEntryEditor(entry, DisplayService.FindTarget(entry, Displays.ToList()));
                editor.Edited += EditorEdited;
                EntryEditors.Add(editor);
            }
        }

        public void RemoveEntry(DisplayEntryEditor editor)
        {
            if (_selectedPreset == null) return;
            _selectedPreset.Entries.Remove(editor.Entry);
            _selectedPreset.NotifySummaryChanged();
            RebuildEditors();
            PresetEdited?.Invoke(this, EventArgs.Empty);
        }

        private void EditorEdited(object? sender, EventArgs e)
        {
            _selectedPreset?.NotifySummaryChanged();
            PresetEdited?.Invoke(this, EventArgs.Empty);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value; OnPropertyChanged(name); return true;
        }
    }

    /// <summary>Choices for one entry of a display preset, offered from what the target display supports.</summary>
    public sealed class DisplayEntryEditor : INotifyPropertyChanged
    {
        public const string Unchanged = "Unchanged";
        public const string On = "On";
        public const string Off = "Off";

        public DisplayEntryEditor(DisplayPresetEntry entry, DisplayInfo? display)
        {
            Entry = entry;
            Display = display;
        }

        public DisplayPresetEntry Entry { get; }
        public DisplayInfo? Display { get; }

        public string TargetText => Entry.TargetText;
        public string CurrentText => Display == null ? "Not connected now; the saved values are kept." : $"Now: {Display.Summary}";

        // ---- Resolution ----
        public IReadOnlyList<string> ResolutionOptions
        {
            get
            {
                var options = new List<string> { Unchanged };
                if (Display != null)
                    options.AddRange(Display.Modes.Select(m => (m.Width, m.Height)).Distinct().Select(r => ResolutionText(r.Width, r.Height)));
                AddIfMissing(options, Entry.Width.HasValue && Entry.Height.HasValue ? ResolutionText(Entry.Width.Value, Entry.Height.Value) : null);
                return options;
            }
        }

        public string SelectedResolution
        {
            get => Entry.Width.HasValue && Entry.Height.HasValue ? ResolutionText(Entry.Width.Value, Entry.Height.Value) : Unchanged;
            set
            {
                if (value == null || value == SelectedResolution) return;
                if (TryParseResolution(value, out int width, out int height)) { Entry.Width = width; Entry.Height = height; }
                else { Entry.Width = null; Entry.Height = null; }
                Changed(nameof(SelectedResolution), nameof(RefreshOptions), nameof(ScaleOptions));
            }
        }

        // ---- Refresh rate ----
        public IReadOnlyList<string> RefreshOptions
        {
            get
            {
                var options = new List<string> { Unchanged };
                if (Display != null)
                {
                    int width = Entry.Width ?? Display.Width, height = Entry.Height ?? Display.Height;
                    options.AddRange(Display.Modes.Where(m => m.Width == width && m.Height == height)
                        .Select(m => m.RefreshHz).Distinct().OrderByDescending(hz => hz).Select(RefreshText));
                }
                AddIfMissing(options, Entry.RefreshHz.HasValue ? RefreshText(Entry.RefreshHz.Value) : null);
                return options;
            }
        }

        public string SelectedRefresh
        {
            get => Entry.RefreshHz.HasValue ? RefreshText(Entry.RefreshHz.Value) : Unchanged;
            set
            {
                if (value == null || value == SelectedRefresh) return;
                Entry.RefreshHz = TryParseNumber(value, " Hz", out int hz) ? hz : null;
                Changed(nameof(SelectedRefresh));
            }
        }

        // ---- Scale ----
        public IReadOnlyList<string> ScaleOptions
        {
            get
            {
                var options = new List<string> { Unchanged };
                bool sameResolution = Display != null && (Entry.Width ?? Display.Width) == Display.Width && (Entry.Height ?? Display.Height) == Display.Height;
                // Offered steps depend on the resolution: the current list is exact only at the current resolution.
                IEnumerable<int> steps = sameResolution && Display!.SupportedScales.Count > 0 ? Display.SupportedScales : WindowsDisplayPlatform.ScaleSteps;
                options.AddRange(steps.Select(ScaleText));
                AddIfMissing(options, Entry.ScalePercent.HasValue ? ScaleText(Entry.ScalePercent.Value) : null);
                return options;
            }
        }

        public string SelectedScale
        {
            get => Entry.ScalePercent.HasValue ? ScaleText(Entry.ScalePercent.Value) : Unchanged;
            set
            {
                if (value == null || value == SelectedScale) return;
                Entry.ScalePercent = TryParseNumber(value, "%", out int percent) ? percent : null;
                Changed(nameof(SelectedScale));
            }
        }

        // ---- HDR ----
        public IReadOnlyList<string> HdrOptions { get; } = new[] { Unchanged, On, Off };
        public string HdrNote => Display == null || Display.HdrSupported ? string.Empty : "This display does not report HDR support.";

        public string SelectedHdr
        {
            get => Entry.Hdr switch { true => On, false => Off, _ => Unchanged };
            set
            {
                if (value == null || value == SelectedHdr) return;
                Entry.Hdr = value == On ? true : value == Off ? false : null;
                Changed(nameof(SelectedHdr));
            }
        }

        public event EventHandler? Edited;

        public static string ResolutionText(int width, int height) => $"{width} × {height}";
        public static string RefreshText(int hz) => $"{hz} Hz";
        public static string ScaleText(int percent) => $"{percent}%";

        public static bool TryParseResolution(string text, out int width, out int height)
        {
            width = height = 0;
            var parts = text.Split('×', 'x', 'X');
            return parts.Length == 2
                && int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out width)
                && int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out height)
                && width > 0 && height > 0;
        }

        private static bool TryParseNumber(string text, string suffix, out int value)
        {
            value = 0;
            return text.EndsWith(suffix, StringComparison.Ordinal)
                && int.TryParse(text[..^suffix.Length].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0;
        }

        private static void AddIfMissing(List<string> options, string? value)
        {
            if (value != null && !options.Contains(value)) options.Add(value);
        }

        private void Changed(params string[] names)
        {
            foreach (var name in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
            Edited?.Invoke(this, EventArgs.Empty);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
