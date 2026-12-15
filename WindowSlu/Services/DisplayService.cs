using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WindowSlu.Models;

namespace WindowSlu.Services
{
    /// <summary>
    /// Applies display presets and remembers what they replaced.
    /// Order per monitor: resolution/refresh rate → HDR → scale (the offered scales depend on the resolution).
    /// Every requested setting is read back from Windows; one failing setting never stops the others.
    /// </summary>
    public sealed class DisplayService
    {
        private readonly IDisplayPlatform _platform;
        private readonly string _snapshotPath;
        private DisplaySnapshot? _snapshot;

        public DisplayService(IDisplayPlatform platform, string? snapshotPath = null)
        {
            _platform = platform;
            _snapshotPath = snapshotPath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WindowSlu", "display-restore.json");
            _snapshot = JsonFileStore.Load<DisplaySnapshot>(_snapshotPath, out var error);
            LastError = error;
        }

        public string? LastError { get; private set; }

        /// <summary>The settings before the latest Apply; also kept on disk so it survives a restart.</summary>
        public DisplaySnapshot? Snapshot => _snapshot;
        public bool CanRestore => _snapshot != null && _snapshot.Entries.Count > 0;

        public IReadOnlyList<DisplayInfo> GetDisplays()
        {
            try { LastError = null; return _platform.GetDisplays(); }
            catch (Exception ex)
            {
                LastError = $"Could not read the display settings: {ex.Message}";
                LoggingService.LogError(LastError);
                return Array.Empty<DisplayInfo>();
            }
        }

        /// <summary>A preset holding every active display's current settings (the primary display as "Primary display").</summary>
        public DisplayPreset Capture(string name) => new()
        {
            Name = name,
            Entries = GetDisplays().Select(d => EntryFor(d, targetPrimary: d.IsPrimary)).ToList()
        };

        /// <summary>The current settings of one display as an entry (used by Capture and the restore snapshot).</summary>
        public static DisplayPresetEntry EntryFor(DisplayInfo display, bool targetPrimary) => new()
        {
            TargetPrimary = targetPrimary,
            MonitorDevicePath = display.DevicePath,
            MonitorName = display.FriendlyName.Length > 0 ? display.FriendlyName : display.DeviceName,
            Width = display.Width,
            Height = display.Height,
            RefreshHz = display.RefreshHz,
            ScalePercent = display.ScalePercent,
            Hdr = display.HdrSupported ? display.HdrEnabled : null
        };

        /// <summary>Primary entries follow whichever display is primary; others need the same monitor (device path, then name).</summary>
        public static DisplayInfo? FindTarget(DisplayPresetEntry entry, IReadOnlyList<DisplayInfo> displays)
        {
            if (entry.TargetPrimary) return displays.FirstOrDefault(d => d.IsPrimary) ?? (displays.Count == 1 ? displays[0] : null);
            if (!string.IsNullOrEmpty(entry.MonitorDevicePath))
            {
                var byPath = displays.FirstOrDefault(d => string.Equals(d.DevicePath, entry.MonitorDevicePath, StringComparison.OrdinalIgnoreCase));
                if (byPath != null) return byPath;
            }
            if (string.IsNullOrEmpty(entry.MonitorName)) return null;
            var byName = displays.Where(d => string.Equals(d.FriendlyName, entry.MonitorName, StringComparison.OrdinalIgnoreCase)
                                          || string.Equals(d.DeviceName, entry.MonitorName, StringComparison.OrdinalIgnoreCase)).ToList();
            return byName.Count == 1 ? byName[0] : null; // two identical monitors: do not guess
        }

        /// <summary>
        /// The offered mode for a resolution. Without a requested rate the current rate is kept when offered, else the highest.
        /// A requested rate that is not offered uses the nearest one (the higher on a tie), explained in <paramref name="note"/>.
        /// </summary>
        public static DisplayMode? ChooseMode(DisplayInfo display, int width, int height, int? refreshHz, out string? note)
        {
            note = null;
            var candidates = display.Modes.Where(m => m.Width == width && m.Height == height).ToList();
            if (candidates.Count == 0) return null;
            if (refreshHz is int wanted)
            {
                var exact = candidates.FirstOrDefault(m => m.RefreshHz == wanted);
                if (exact != null) return exact;
                var nearest = candidates.OrderBy(m => Math.Abs(m.RefreshHz - wanted)).ThenByDescending(m => m.RefreshHz).First();
                note = $"{wanted} Hz is not offered at {width} × {height}; used {nearest.RefreshHz} Hz";
                return nearest;
            }
            return candidates.FirstOrDefault(m => m.RefreshHz == display.RefreshHz) ?? candidates.OrderByDescending(m => m.RefreshHz).First();
        }

        /// <summary>Saves the current settings of the affected displays, then applies the preset.</summary>
        public DisplayApplyResult Apply(DisplayPreset preset)
        {
            var displays = GetDisplays();
            var targets = preset.Entries.Where(e => e.ChangesAnything).Select(e => (Entry: e, Display: FindTarget(e, displays)))
                .Where(t => t.Display != null).ToList();
            var affected = targets.Select(t => t.Display!).Distinct().Select(d => EntryFor(d, targetPrimary: false)).ToList();
            var result = new DisplayApplyResult();
            // Applying a preset that is already in place keeps the earlier snapshot, so Restore previous still goes back to before it.
            if (affected.Count > 0 && targets.Any(t => NeedsChange(t.Entry, t.Display!)))
            {
                _snapshot = new DisplaySnapshot { PresetName = preset.Name, Entries = affected };
                if (!JsonFileStore.Save(_snapshotPath, _snapshot, out var error))
                    result.Details.Add($"{error} Restore previous works until WindowSlu exits.");
            }
            ApplyEntries(preset.Entries, result, displays);
            return result;
        }

        /// <summary>True when applying the entry would change something on the display (values the display cannot take change nothing).</summary>
        public static bool NeedsChange(DisplayPresetEntry entry, DisplayInfo display)
        {
            if (entry.Width.HasValue || entry.Height.HasValue || entry.RefreshHz.HasValue)
            {
                var mode = ChooseMode(display, entry.Width ?? display.Width, entry.Height ?? display.Height, entry.RefreshHz, out _);
                if (mode != null && (mode.Width != display.Width || mode.Height != display.Height || mode.RefreshHz != display.RefreshHz)) return true;
            }
            if (entry.Hdr is bool hdr && display.HdrSupported && hdr != display.HdrEnabled) return true;
            if (entry.ScalePercent is int scale && display.ScalePercent is int current && scale != current) return true;
            return false;
        }

        /// <summary>Goes back to the settings saved by the latest Apply.</summary>
        public DisplayApplyResult RestorePrevious()
        {
            var result = new DisplayApplyResult();
            if (!CanRestore)
            {
                result.Unmatched = 1;
                result.Details.Add("No previous display settings are saved. Apply a display preset first.");
                return result;
            }
            ApplyEntries(_snapshot!.Entries, result, GetDisplays());
            return result;
        }

        private void ApplyEntries(IEnumerable<DisplayPresetEntry> entries, DisplayApplyResult result, IReadOnlyList<DisplayInfo> displays)
        {
            foreach (var entry in entries.Where(e => e.ChangesAnything))
            {
                var target = FindTarget(entry, displays);
                if (target == null)
                {
                    result.Unmatched++;
                    result.Details.Add($"{entry.TargetText}: not connected; skipped.");
                    continue;
                }
                target = ApplyMode(entry, target, result);
                target = ApplyHdr(entry, target, result);
                ApplyScale(entry, target, result);
                displays = GetDisplays();
            }
        }

        private DisplayInfo ApplyMode(DisplayPresetEntry entry, DisplayInfo target, DisplayApplyResult result)
        {
            if (!entry.Width.HasValue && !entry.Height.HasValue && !entry.RefreshHz.HasValue) return target;
            string name = target.DisplayName;
            int width = entry.Width ?? target.Width, height = entry.Height ?? target.Height;
            var mode = ChooseMode(target, width, height, entry.RefreshHz, out var note);
            if (mode == null)
            {
                result.Failed++;
                result.Details.Add($"{name}: {width} × {height} is not offered by this display.");
                return target;
            }
            if (note != null) result.Details.Add($"{name}: {note}.");
            if (mode.Width == target.Width && mode.Height == target.Height && mode.RefreshHz == target.RefreshHz)
            {
                result.Succeeded++;
                result.Details.Add($"{name}: already {mode}.");
                return target;
            }
            if (!Call(() => _platform.SetMode(target, mode, out var e) ? null : e ?? "unknown error", out var error))
            {
                result.Failed++;
                result.Details.Add($"{name}: {error}");
                return Reread(target);
            }
            var after = Reread(target);
            if (after.Width == mode.Width && after.Height == mode.Height && after.RefreshHz == mode.RefreshHz)
            {
                result.Succeeded++; result.Changed++;
                result.Details.Add($"{name}: {mode}.");
            }
            else
            {
                result.Failed++;
                result.Details.Add($"{name}: asked for {mode}, Windows reports {after.Width} × {after.Height} @ {after.RefreshHz} Hz.");
            }
            return after;
        }

        private DisplayInfo ApplyHdr(DisplayPresetEntry entry, DisplayInfo target, DisplayApplyResult result)
        {
            if (entry.Hdr is not bool wanted) return target;
            string name = target.DisplayName, state = wanted ? "on" : "off";
            if (!target.HdrSupported)
            {
                if (wanted) { result.Failed++; result.Details.Add($"{name}: does not support HDR."); }
                else { result.Succeeded++; result.Details.Add($"{name}: HDR not supported, so it is off."); }
                return target;
            }
            if (target.HdrEnabled == wanted)
            {
                result.Succeeded++; result.Details.Add($"{name}: HDR already {state}.");
                return target;
            }
            if (!Call(() => _platform.SetHdr(target, wanted, out var e) ? null : e ?? "unknown error", out var error))
            {
                result.Failed++; result.Details.Add($"{name}: {error}");
                return Reread(target);
            }
            var after = Reread(target);
            if (after.HdrEnabled == wanted) { result.Succeeded++; result.Changed++; result.Details.Add($"{name}: HDR {state}."); }
            else { result.Failed++; result.Details.Add($"{name}: asked for HDR {state}, Windows reports HDR {(after.HdrEnabled ? "on" : "off")}."); }
            return after;
        }

        private void ApplyScale(DisplayPresetEntry entry, DisplayInfo target, DisplayApplyResult result)
        {
            if (entry.ScalePercent is not int wanted) return;
            string name = target.DisplayName;
            if (target.ScalePercent == null)
            {
                result.Failed++; result.Details.Add($"{name}: this Windows version does not let WindowSlu change the scale.");
                return;
            }
            if (target.ScalePercent == wanted) { result.Succeeded++; result.Details.Add($"{name}: scale already {wanted}%."); return; }
            if (target.SupportedScales.Count > 0 && !target.SupportedScales.Contains(wanted))
            {
                result.Failed++;
                result.Details.Add($"{name}: scale {wanted}% is not offered at {target.Width} × {target.Height} (offered: {string.Join(", ", target.SupportedScales.Select(s => s + "%"))}).");
                return;
            }
            if (!Call(() => _platform.SetScale(target, wanted, out var e) ? null : e ?? "unknown error", out var error))
            {
                result.Failed++; result.Details.Add($"{name}: {error}");
                return;
            }
            var after = Reread(target);
            if (after.ScalePercent == wanted) { result.Succeeded++; result.Changed++; result.Details.Add($"{name}: scale {wanted}%."); }
            else { result.Failed++; result.Details.Add($"{name}: asked for scale {wanted}%, Windows reports {after.ScalePercent?.ToString() ?? "unknown"}%."); }
        }

        /// <summary>Runs a platform call; a thrown exception is a failure of that setting only.</summary>
        private static bool Call(Func<string?> call, out string? error)
        {
            try { error = call(); }
            catch (Exception ex) { error = ex.Message; LoggingService.LogError($"Display change failed: {ex}"); }
            return error == null;
        }

        /// <summary>The same monitor read again after a change; its old state when it cannot be found any more.</summary>
        private DisplayInfo Reread(DisplayInfo before)
        {
            var displays = GetDisplays();
            return (!string.IsNullOrEmpty(before.DevicePath)
                       ? displays.FirstOrDefault(d => string.Equals(d.DevicePath, before.DevicePath, StringComparison.OrdinalIgnoreCase))
                       : displays.FirstOrDefault(d => string.Equals(d.DeviceName, before.DeviceName, StringComparison.OrdinalIgnoreCase)))
                   ?? before;
        }
    }
}
