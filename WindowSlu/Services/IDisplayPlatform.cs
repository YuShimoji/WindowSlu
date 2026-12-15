using System;
using System.Collections.Generic;
using WindowSlu.Models;

namespace WindowSlu.Services
{
    /// <summary>Boundary around the operating-system display settings calls (like <see cref="IHotkeyPlatform"/> for hotkeys).</summary>
    public interface IDisplayPlatform
    {
        /// <summary>The active displays with their current mode, offered modes, scale and HDR state.</summary>
        IReadOnlyList<DisplayInfo> GetDisplays();
        bool SetMode(DisplayInfo display, DisplayMode mode, out string? error);
        bool SetHdr(DisplayInfo display, bool enabled, out string? error);
        bool SetScale(DisplayInfo display, int percent, out string? error);
    }

    /// <summary>For isolated hosts (tests): reports no displays and never changes the real ones.</summary>
    public sealed class NullDisplayPlatform : IDisplayPlatform
    {
        public IReadOnlyList<DisplayInfo> GetDisplays() => Array.Empty<DisplayInfo>();
        public bool SetMode(DisplayInfo display, DisplayMode mode, out string? error) { error = "No display access in this host."; return false; }
        public bool SetHdr(DisplayInfo display, bool enabled, out string? error) { error = "No display access in this host."; return false; }
        public bool SetScale(DisplayInfo display, int percent, out string? error) { error = "No display access in this host."; return false; }
    }
}
