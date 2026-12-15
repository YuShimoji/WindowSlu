using System.IO;
using WindowSlu.Models;
using WindowSlu.Services;
using WindowSlu.ViewModels;

namespace WindowSlu.Tests;

/// <summary>Display presets with an in-memory platform: order, read-back, partial failures, restore and saving.</summary>
public sealed class DisplayPresetTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WindowSlu.DisplayTests", Guid.NewGuid().ToString("N"));
    private string SnapshotPath => Path.Combine(_directory, "display-restore.json");

    private static DisplayPreset Remote(int? width = 1920, int? height = 1080, int? hz = 60, int? scale = 100, bool? hdr = false) => new()
    {
        Name = "Remote",
        Entries = { new DisplayPresetEntry { TargetPrimary = true, Width = width, Height = height, RefreshHz = hz, ScalePercent = scale, Hdr = hdr } }
    };

    [Fact]
    public void CaptureRecordsEveryDisplayAndFollowsThePrimary()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        var preset = new DisplayService(platform, SnapshotPath).Capture("Desk");

        Assert.Equal("Desk", preset.Name);
        Assert.Equal(2, preset.Entries.Count);
        var primary = preset.Entries[0];
        Assert.True(primary.TargetPrimary);
        Assert.Equal((3840, 2160, 60, 150, (bool?)true), (primary.Width!.Value, primary.Height!.Value, primary.RefreshHz!.Value, primary.ScalePercent!.Value, primary.Hdr));
        var side = preset.Entries[1];
        Assert.False(side.TargetPrimary);
        Assert.Equal(@"\\?\DISPLAY#TEST0002#2", side.MonitorDevicePath);
        Assert.Null(side.Hdr); // no HDR support: the preset leaves HDR alone
        Assert.Empty(platform.Calls); // capturing changes nothing
    }

    [Fact]
    public void ApplyChangesResolutionThenHdrThenScaleAndReadsEachBack()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        var service = new DisplayService(platform, SnapshotPath);

        var result = service.Apply(Remote());

        Assert.Equal((3, 0, 3, 0), (result.Succeeded, result.Failed, result.Changed, result.Unmatched));
        Assert.Equal(new[] { @"mode \\.\DISPLAY1 1920 × 1080 @ 60 Hz", @"hdr \\.\DISPLAY1 False", @"scale \\.\DISPLAY1 100" }, platform.Calls);
        var primary = platform.Monitors[0];
        Assert.Equal((1920, 1080, 60, false, (int?)100), (primary.Width, primary.Height, primary.RefreshHz, primary.HdrEnabled, primary.Scale));
        Assert.Equal((1920, 1080), (platform.Monitors[1].Width, platform.Monitors[1].Height)); // not in the preset: untouched
        Assert.True(File.Exists(SnapshotPath));
    }

    [Fact]
    public void RestorePreviousGoesBackAlsoAfterARestart()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        new DisplayService(platform, SnapshotPath).Apply(Remote());

        var restarted = new DisplayService(platform, SnapshotPath); // reads display-restore.json
        Assert.True(restarted.CanRestore);
        Assert.Equal("Remote", restarted.Snapshot!.PresetName);
        var result = restarted.RestorePrevious();

        Assert.Equal(0, result.Failed);
        var primary = platform.Monitors[0];
        Assert.Equal((3840, 2160, 60, true, (int?)150), (primary.Width, primary.Height, primary.RefreshHz, primary.HdrEnabled, primary.Scale));
    }

    [Fact]
    public void SettingsAlreadyInPlaceAreReportedWithoutCallingWindows()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        var result = new DisplayService(platform, SnapshotPath).Apply(Remote(3840, 2160, 60, 150, true));
        Assert.Equal((3, 0, 0), (result.Succeeded, result.Failed, result.Changed));
        Assert.Empty(platform.Calls);
        Assert.Contains(result.Details, d => d.Contains("already"));
        Assert.False(File.Exists(SnapshotPath)); // nothing changed: nothing to go back to
    }

    [Fact]
    public void ApplyingTheSamePresetAgainKeepsTheWayBack()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        var service = new DisplayService(platform, SnapshotPath);
        service.Apply(Remote());
        var second = service.Apply(Remote()); // e.g. the hotkey pressed twice
        Assert.Equal(0, second.Changed);
        service.RestorePrevious();
        Assert.Equal((3840, 2160), (platform.Monitors[0].Width, platform.Monitors[0].Height));
    }

    [Fact]
    public void ScaleFailureIsReportedAndTheOtherSettingsStillApply()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        platform.FailScale = true;
        var result = new DisplayService(platform, SnapshotPath).Apply(Remote(scale: 125, hdr: null));

        Assert.Equal((1, 1, 1), (result.Succeeded, result.Failed, result.Changed));
        Assert.Equal(1920, platform.Monitors[0].Width);
        Assert.Contains(result.Details, d => d.Contains("refused the scale"));
    }

    [Fact]
    public void HdrOnAnUnsupportedDisplayFailsWhileOffIsAlreadyTrue()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        var service = new DisplayService(platform, SnapshotPath);
        var entry = new DisplayPresetEntry { TargetPrimary = false, MonitorDevicePath = @"\\?\DISPLAY#TEST0002#2", Hdr = true };

        var on = service.Apply(new DisplayPreset { Name = "HDR", Entries = { entry } });
        Assert.Equal((0, 1), (on.Succeeded, on.Failed));
        Assert.Contains(on.Details, d => d.Contains("does not support HDR"));

        entry.Hdr = false;
        var off = service.Apply(new DisplayPreset { Name = "SDR", Entries = { entry } });
        Assert.Equal((1, 0), (off.Succeeded, off.Failed));
        Assert.DoesNotContain(platform.Calls, c => c.StartsWith("hdr"));
    }

    [Fact]
    public void ScaleNotOfferedAtTheResolutionIsRefusedBeforeCallingWindows()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        var result = new DisplayService(platform, SnapshotPath).Apply(Remote(scale: 300, hdr: null)); // 300% exists at 4K only

        Assert.Equal(1, result.Failed);
        Assert.Contains(result.Details, d => d.Contains("300% is not offered") && d.Contains("175%"));
        Assert.DoesNotContain(platform.Calls, c => c.StartsWith("scale"));
    }

    [Fact]
    public void ScaleThatWindowsDoesNotReportCannotBeChanged()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        platform.Monitors[0].Scale = null;
        var result = new DisplayService(platform, SnapshotPath).Apply(Remote(null, null, null, 125, null));
        Assert.Equal(1, result.Failed);
        Assert.Contains(result.Details, d => d.Contains("does not let WindowSlu change the scale"));
    }

    [Fact]
    public void ModeThatWindowsAcceptsButDoesNotApplyIsAFailure()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        platform.IgnoreModeChanges = true;
        var result = new DisplayService(platform, SnapshotPath).Apply(Remote(scale: null, hdr: null));
        Assert.Equal((0, 1, 0), (result.Succeeded, result.Failed, result.Changed));
        Assert.Contains(result.Details, d => d.Contains("Windows reports 3840 × 2160 @ 60 Hz"));
    }

    [Fact]
    public void ResolutionTheDisplayDoesNotOfferIsReported()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        var result = new DisplayService(platform, SnapshotPath).Apply(Remote(1600, 900, null, null, null));
        Assert.Equal(1, result.Failed);
        Assert.Contains(result.Details, d => d.Contains("1600 × 900 is not offered"));
        Assert.Empty(platform.Calls);
    }

    [Fact]
    public void RefreshRateUsesTheNearestOfferedRateAndExplainsIt()
    {
        var display = FakeDisplayPlatform.TwoMonitors().GetDisplays()[0];
        Assert.Equal(120, DisplayService.ChooseMode(display, 1920, 1080, 100, out var note)!.RefreshHz);
        Assert.Contains("100 Hz is not offered", note);
        Assert.Equal(120, DisplayService.ChooseMode(display, 1920, 1080, 90, out _)!.RefreshHz); // tie between 60 and 120: the higher
        Assert.Equal(144, DisplayService.ChooseMode(display, 1920, 1080, 144, out note)!.RefreshHz);
        Assert.Null(note);
        Assert.Equal(60, DisplayService.ChooseMode(display, 1920, 1080, null, out _)!.RefreshHz); // keeps the current 60 Hz
        Assert.Null(DisplayService.ChooseMode(display, 1600, 900, null, out _));
    }

    [Fact]
    public void TargetsAreFoundByPrimaryDevicePathOrAUniqueName()
    {
        var displays = FakeDisplayPlatform.TwoMonitors().GetDisplays();
        Assert.Same(displays[0], DisplayService.FindTarget(new DisplayPresetEntry { TargetPrimary = true }, displays));
        Assert.Same(displays[1], DisplayService.FindTarget(new DisplayPresetEntry { TargetPrimary = false, MonitorDevicePath = @"\\?\DISPLAY#TEST0002#2" }, displays));
        Assert.Same(displays[1], DisplayService.FindTarget(new DisplayPresetEntry { TargetPrimary = false, MonitorDevicePath = "moved", MonitorName = "Side Monitor" }, displays));
        Assert.Null(DisplayService.FindTarget(new DisplayPresetEntry { TargetPrimary = false, MonitorDevicePath = "gone" }, displays));

        var twins = FakeDisplayPlatform.TwoMonitors();
        twins.Monitors[1].FriendlyName = "Test Monitor";
        Assert.Null(DisplayService.FindTarget(new DisplayPresetEntry { TargetPrimary = false, MonitorName = "Test Monitor" }, twins.GetDisplays())); // never guess between twins
    }

    [Fact]
    public void DisconnectedDisplayIsSkippedAndNothingToRestoreIsSaid()
    {
        var platform = FakeDisplayPlatform.TwoMonitors();
        var service = new DisplayService(platform, SnapshotPath);
        Assert.False(service.CanRestore);
        var nothing = service.RestorePrevious();
        Assert.Equal(1, nothing.Unmatched);
        Assert.Contains(nothing.Details, d => d.Contains("No previous display settings"));

        var result = service.Apply(new DisplayPreset
        {
            Name = "Gone",
            Entries = { new DisplayPresetEntry { TargetPrimary = false, MonitorDevicePath = "gone", MonitorName = "TV", Width = 1920, Height = 1080 } }
        });
        Assert.Equal(1, result.Unmatched);
        Assert.Contains(result.Details, d => d.Contains("TV: not connected"));
        Assert.False(service.CanRestore); // nothing was affected, nothing to go back to
    }

    [Fact]
    public void PresetsAreSavedReloadedAndEachDeletionUndoesItself()
    {
        string file = Path.Combine(_directory, "display-presets.json");
        var store = new DisplayPresetService(file);
        var a = new DisplayService(FakeDisplayPlatform.TwoMonitors(), SnapshotPath).Capture(store.UniqueName("Remote"));
        Assert.True(store.Add(a));
        var b = Remote(); b.Name = store.UniqueName("Remote"); b.HotKey = "Ctrl+Alt+Shift+1"; b.ConfirmWithRevert = false;
        Assert.Equal("Remote 2", b.Name);
        Assert.True(store.Add(b));

        var reloaded = new DisplayPresetService(file);
        Assert.Equal(new[] { "Remote", "Remote 2" }, reloaded.Presets.Select(p => p.Name));
        var loaded = reloaded.Presets[1];
        Assert.Equal(("Ctrl+Alt+Shift+1", false, 1920, (bool?)false), (loaded.HotKey, loaded.ConfirmWithRevert, loaded.Entries[0].Width!.Value, loaded.Entries[0].Hdr));
        Assert.Equal(2, reloaded.Presets[0].Entries.Count);

        Assert.True(store.Delete(a.Id)); Assert.True(store.Delete(b.Id));
        Assert.True(store.UndoDelete(a, out var restored)); // the older deletion, not the latest
        Assert.Same(a, restored);
        Assert.True(store.IsDeleted(b));
        Assert.False(store.UndoDelete(a, out _)); // already restored
        Assert.Equal(new[] { "Remote" }, new DisplayPresetService(file).Presets.Select(p => p.Name));
    }

    [Fact]
    public void EditorOffersWhatTheDisplaySupportsAndWritesTheEntry()
    {
        var display = FakeDisplayPlatform.TwoMonitors().GetDisplays()[0];
        var entry = new DisplayPresetEntry { TargetPrimary = true };
        var editor = new DisplayEntryEditor(entry, display);
        int edits = 0; editor.Edited += (s, e) => edits++;

        Assert.Equal(new[] { "Unchanged", "3840 × 2160", "2560 × 1440", "1920 × 1080" }, editor.ResolutionOptions);
        Assert.Equal(new[] { "Unchanged", "60 Hz", "30 Hz" }, editor.RefreshOptions); // the current resolution's rates
        Assert.Contains("300%", editor.ScaleOptions);

        editor.SelectedResolution = "1920 × 1080";
        Assert.Equal((1920, 1080), (entry.Width!.Value, entry.Height!.Value));
        Assert.Equal(new[] { "Unchanged", "144 Hz", "120 Hz", "60 Hz" }, editor.RefreshOptions);
        editor.SelectedRefresh = "120 Hz"; editor.SelectedScale = "125%"; editor.SelectedHdr = DisplayEntryEditor.Off;
        Assert.Equal((120, 125, (bool?)false), (entry.RefreshHz!.Value, entry.ScalePercent!.Value, entry.Hdr));
        Assert.Equal("Primary display: 1920 × 1080, 120 Hz, scale 125%, HDR off", entry.Summary);

        editor.SelectedResolution = DisplayEntryEditor.Unchanged; editor.SelectedHdr = DisplayEntryEditor.Unchanged;
        Assert.Null(entry.Width); Assert.Null(entry.Hdr);
        Assert.Equal(6, edits);

        var offline = new DisplayEntryEditor(new DisplayPresetEntry { TargetPrimary = false, MonitorName = "TV", Width = 1280, Height = 720 }, null);
        Assert.Equal(new[] { "Unchanged", "1280 × 720" }, offline.ResolutionOptions); // the saved value stays selectable
        Assert.Contains("Not connected", offline.CurrentText);
    }

    [Fact]
    public void LaunchArgumentsAskTheRunningCopyToExit()
    {
        Assert.Equal(App.LaunchRequest.ExitRunningCopy, App.ParseArguments(new[] { "--exit" }));
        Assert.Equal(App.LaunchRequest.ExitRunningCopy, App.ParseArguments(new[] { "/EXIT" }));
        Assert.Equal(App.LaunchRequest.Start, App.ParseArguments(Array.Empty<string>()));
    }

    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
