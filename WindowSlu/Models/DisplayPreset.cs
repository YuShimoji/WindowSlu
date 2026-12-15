using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace WindowSlu.Models
{
    /// <summary>One video mode a display offers (32-bit colour modes only).</summary>
    public sealed record DisplayMode(int Width, int Height, int RefreshHz)
    {
        public string ResolutionText => $"{Width} × {Height}";
        public override string ToString() => $"{Width} × {Height} @ {RefreshHz} Hz";
    }

    /// <summary>The current state of one active display, read from Windows. Runtime only, never saved.</summary>
    public sealed class DisplayInfo
    {
        /// <summary>GDI name such as \\.\DISPLAY1. It can change when monitors are reconnected.</summary>
        public string DeviceName { get; init; } = string.Empty;
        /// <summary>Monitor device path; stays the same for the same monitor on the same port across restarts.</summary>
        public string DevicePath { get; init; } = string.Empty;
        public string FriendlyName { get; init; } = string.Empty;
        public bool IsPrimary { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public int RefreshHz { get; init; }
        public bool HdrSupported { get; init; }
        public bool HdrEnabled { get; init; }
        /// <summary>Null when this Windows version does not report the scale.</summary>
        public int? ScalePercent { get; init; }
        public IReadOnlyList<int> SupportedScales { get; init; } = Array.Empty<int>();
        public IReadOnlyList<DisplayMode> Modes { get; init; } = Array.Empty<DisplayMode>();

        public string DisplayName
        {
            get
            {
                string name = FriendlyName.Length > 0 ? FriendlyName : DeviceName;
                return IsPrimary ? name + " (primary)" : name;
            }
        }

        public string Summary =>
            $"{Width} × {Height} @ {RefreshHz} Hz · scale {(ScalePercent.HasValue ? ScalePercent + "%" : "unknown")} · HDR {(HdrSupported ? (HdrEnabled ? "on" : "off") : "unsupported")}";

        public override string ToString() => $"{DisplayName}: {Summary}";
    }

    /// <summary>What one display preset changes on one monitor. Every null value means "leave as it is".</summary>
    public sealed class DisplayPresetEntry : INotifyPropertyChanged
    {
        private bool _targetPrimary = true;
        private string? _monitorDevicePath;
        private string? _monitorName;
        private int? _width, _height, _refreshHz, _scalePercent;
        private bool? _hdr;

        /// <summary>True: whichever display is primary when the preset is applied. False: the monitor in <see cref="MonitorDevicePath"/>.</summary>
        public bool TargetPrimary { get => _targetPrimary; set => Set(ref _targetPrimary, value); }
        public string? MonitorDevicePath { get => _monitorDevicePath; set => Set(ref _monitorDevicePath, value); }
        /// <summary>The monitor's name when the entry was made; shown when the monitor is not connected.</summary>
        public string? MonitorName { get => _monitorName; set => Set(ref _monitorName, value); }
        public int? Width { get => _width; set => Set(ref _width, value); }
        public int? Height { get => _height; set => Set(ref _height, value); }
        public int? RefreshHz { get => _refreshHz; set => Set(ref _refreshHz, value); }
        public int? ScalePercent { get => _scalePercent; set => Set(ref _scalePercent, value); }
        public bool? Hdr { get => _hdr; set => Set(ref _hdr, value); }

        [JsonIgnore]
        public string TargetText => TargetPrimary ? "Primary display" : (MonitorName ?? MonitorDevicePath ?? "Unknown monitor");

        [JsonIgnore]
        public string Summary
        {
            get
            {
                var parts = new List<string>();
                if (Width.HasValue || Height.HasValue)
                    parts.Add($"{Width?.ToString() ?? "current"} × {Height?.ToString() ?? "current"}");
                if (RefreshHz.HasValue) parts.Add($"{RefreshHz} Hz");
                if (ScalePercent.HasValue) parts.Add($"scale {ScalePercent}%");
                if (Hdr.HasValue) parts.Add(Hdr.Value ? "HDR on" : "HDR off");
                return $"{TargetText}: " + (parts.Count == 0 ? "no changes" : string.Join(", ", parts));
            }
        }

        [JsonIgnore]
        public bool ChangesAnything => Width.HasValue || Height.HasValue || RefreshHz.HasValue || ScalePercent.HasValue || Hdr.HasValue;

        public DisplayPresetEntry Clone() => new()
        {
            TargetPrimary = TargetPrimary, MonitorDevicePath = MonitorDevicePath, MonitorName = MonitorName,
            Width = Width, Height = Height, RefreshHz = RefreshHz, ScalePercent = ScalePercent, Hdr = Hdr
        };

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Summary)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TargetText)));
        }
    }

    /// <summary>A named set of display settings (resolution, refresh rate, scale, HDR) applied in one step.</summary>
    public sealed class DisplayPreset : INotifyPropertyChanged
    {
        private string _name = "Display preset";
        private string? _hotKey;
        private bool _confirmWithRevert = true;

        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get => _name; set => Set(ref _name, value); }
        /// <summary>Global hotkey such as "Ctrl+Alt+Shift+1"; registered while global hotkeys are on.</summary>
        public string? HotKey { get => _hotKey; set => Set(ref _hotKey, value); }
        /// <summary>After applying, ask to keep the change and revert automatically when nobody answers.</summary>
        public bool ConfirmWithRevert { get => _confirmWithRevert; set => Set(ref _confirmWithRevert, value); }
        public List<DisplayPresetEntry> Entries { get; set; } = new();

        [JsonIgnore]
        public string Summary => Entries.Count == 0 ? "No displays" : string.Join(Environment.NewLine, Entries.Select(e => e.Summary));

        public void NotifySummaryChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Summary)));

        public override string ToString() => Name;

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>The settings displays had before the latest preset was applied; "Restore previous" goes back to them.</summary>
    public sealed class DisplaySnapshot
    {
        public DateTime SavedAt { get; set; } = DateTime.Now;
        public string PresetName { get; set; } = string.Empty;
        public List<DisplayPresetEntry> Entries { get; set; } = new();
    }

    public sealed class DisplayPresetData
    {
        public List<DisplayPreset> Presets { get; set; } = new();
    }

    /// <summary>Result of applying display settings: <see cref="Changed"/> counts settings Windows really changed.</summary>
    public sealed class DisplayApplyResult : WindowOperationResult
    {
        public int Changed { get; set; }
    }
}
