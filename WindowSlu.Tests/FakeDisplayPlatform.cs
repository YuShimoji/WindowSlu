using WindowSlu.Models;
using WindowSlu.Services;

namespace WindowSlu.Tests;

/// <summary>Displays in memory: tests never read or change the real display settings through this.</summary>
internal sealed class FakeDisplayPlatform : IDisplayPlatform
{
    public sealed class Monitor
    {
        public string DeviceName = @"\\.\DISPLAY1";
        public string DevicePath = @"\\?\DISPLAY#TEST0001#1";
        public string FriendlyName = "Test Monitor";
        public bool IsPrimary = true;
        public int Width = 3840, Height = 2160, RefreshHz = 60;
        public bool HdrSupported = true, HdrEnabled = true;
        public int? Scale = 150;
        public List<DisplayMode> Modes = StandardModes();

        /// <summary>Like Windows: the offered scale steps grow with the resolution.</summary>
        public IReadOnlyList<int> ScalesFor(int width) =>
            Scale == null ? Array.Empty<int>() : width >= 3840 ? new[] { 100, 125, 150, 175, 200, 225, 250, 300 } : new[] { 100, 125, 150, 175 };
    }

    public static List<DisplayMode> StandardModes() => new()
    {
        new(3840, 2160, 60), new(3840, 2160, 30),
        new(2560, 1440, 144), new(2560, 1440, 60),
        new(1920, 1080, 144), new(1920, 1080, 120), new(1920, 1080, 60)
    };

    public List<Monitor> Monitors { get; } = new();
    public List<string> Calls { get; } = new();
    public bool FailScale { get; set; }
    public bool FailHdr { get; set; }
    /// <summary>Accepts mode changes without changing anything (to test the read-back).</summary>
    public bool IgnoreModeChanges { get; set; }

    public IReadOnlyList<DisplayInfo> GetDisplays() => Monitors.Select(m => new DisplayInfo
    {
        DeviceName = m.DeviceName, DevicePath = m.DevicePath, FriendlyName = m.FriendlyName, IsPrimary = m.IsPrimary,
        Width = m.Width, Height = m.Height, RefreshHz = m.RefreshHz,
        HdrSupported = m.HdrSupported, HdrEnabled = m.HdrSupported && m.HdrEnabled,
        ScalePercent = m.Scale, SupportedScales = m.ScalesFor(m.Width), Modes = m.Modes
    }).ToList();

    private Monitor Find(DisplayInfo display) => Monitors.Single(m => m.DevicePath == display.DevicePath);

    public bool SetMode(DisplayInfo display, DisplayMode mode, out string? error)
    {
        Calls.Add($"mode {display.DeviceName} {mode}");
        var monitor = Find(display);
        error = null;
        if (!monitor.Modes.Contains(mode)) { error = "Windows refused the mode (test)."; return false; }
        if (IgnoreModeChanges) return true;
        monitor.Width = mode.Width; monitor.Height = mode.Height; monitor.RefreshHz = mode.RefreshHz;
        if (monitor.Scale is int scale && !monitor.ScalesFor(mode.Width).Contains(scale)) monitor.Scale = 100; // Windows falls back too
        return true;
    }

    public bool SetHdr(DisplayInfo display, bool enabled, out string? error)
    {
        Calls.Add($"hdr {display.DeviceName} {enabled}");
        error = null;
        if (FailHdr) { error = "Windows refused to change HDR (test)."; return false; }
        Find(display).HdrEnabled = enabled;
        return true;
    }

    public bool SetScale(DisplayInfo display, int percent, out string? error)
    {
        Calls.Add($"scale {display.DeviceName} {percent}");
        error = null;
        if (FailScale) { error = "Windows refused the scale (test)."; return false; }
        Find(display).Scale = percent;
        return true;
    }

    /// <summary>A 4K HDR primary and a 1080p secondary without HDR.</summary>
    public static FakeDisplayPlatform TwoMonitors()
    {
        var platform = new FakeDisplayPlatform();
        platform.Monitors.Add(new Monitor());
        platform.Monitors.Add(new Monitor
        {
            DeviceName = @"\\.\DISPLAY2", DevicePath = @"\\?\DISPLAY#TEST0002#2", FriendlyName = "Side Monitor", IsPrimary = false,
            Width = 1920, Height = 1080, RefreshHz = 60, HdrSupported = false, HdrEnabled = false, Scale = 100,
            Modes = new() { new(1920, 1080, 60), new(1280, 720, 60) }
        });
        return platform;
    }
}
