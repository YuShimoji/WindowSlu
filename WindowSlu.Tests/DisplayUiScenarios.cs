using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WindowSlu.Models;
using WindowSlu.Services;
using WindowSlu.ViewModels;

namespace WindowSlu.Tests;

// v2.5.0 Display tab: capture, edit, apply with the keep/revert prompt, restore, hotkeys and tray paths.
// Displays are a FakeDisplayPlatform in memory: the test machine's display settings are never read or changed here.
internal static class DisplayUiScenarios
{
    public const int DisplayTab = 3;

    public static void Run(App app)
    {
        string directory = Path.Combine(Path.GetTempPath(), "WindowSlu.Display", Guid.NewGuid().ToString("N"));
        var displays = FakeDisplayPlatform.TwoMonitors();
        var primary = displays.Monitors[0];
        var window = new MainWindow(directory, false, new NoWindows(), displays) { Title = "WindowSlu isolated display verification", Width = 525, Height = 700 };
        try
        {
            var vm = (MainViewModel)window.DataContext;
            var display = vm.Display;
            window.Show(); Pump(window);
            var tabs = (TabControl)window.FindName("MainTabs");
            Assert.Equal("Display", ((TabItem)tabs.Items[DisplayTab]).Header);
            tabs.SelectedIndex = DisplayTab; Pump(window);

            // 1) The current displays are listed from the platform.
            Assert.Equal(2, display.Displays.Count);
            Assert.Equal(2, ((ItemsControl)window.FindName("DisplayList")).Items.Count);
            Assert.Equal("2 active displays. Values are read from Windows.", display.DisplaysStatus);
            Assert.False(display.CanRestore);

            // 2) Capture current: the first preset is "Remote", with both displays, and is saved.
            Invoke(window, "CaptureDisplayPreset_Click");
            var preset = Assert.Single(display.Store.Presets);
            Assert.Equal("Remote", preset.Name);
            Assert.Same(preset, display.SelectedPreset);
            Assert.Equal(2, preset.Entries.Count);
            Assert.Equal(2, display.EntryEditors.Count);
            Assert.StartsWith("Captured display preset 'Remote' (2 displays)", vm.StatusText);
            Assert.True(File.Exists(Path.Combine(directory, "display-presets.json")));

            // 3) Editing in the tab saves at once: 1080p 120 Hz, scale 125%, HDR off on the primary; the side display is removed.
            var editor = display.EntryEditors[0];
            Assert.Contains("1920 × 1080", editor.ResolutionOptions);
            editor.SelectedResolution = "1920 × 1080";
            Assert.Equal(new[] { DisplayEntryEditor.Unchanged, "144 Hz", "120 Hz", "60 Hz" }, editor.RefreshOptions);
            editor.SelectedRefresh = "120 Hz";
            editor.SelectedScale = "125%";
            editor.SelectedHdr = DisplayEntryEditor.Off;
            Assert.Equal("Display preset 'Remote': saved", vm.StatusText);
            display.RemoveEntry(display.EntryEditors[1]);
            Assert.Single(preset.Entries);
            Assert.Equal("Primary display: 1920 × 1080, 120 Hz, scale 125%, HDR off", preset.Entries[0].Summary);
            var reloaded = Assert.Single(new DisplayPresetService(Path.Combine(directory, "display-presets.json")).Presets);
            Assert.Equal(preset.Entries[0].Summary, Assert.Single(reloaded.Entries).Summary);
            Pump(window);

            // 4) Apply asks to keep the change; Revert goes back to the settings before it.
            window.DisplayConfirmTimeout = TimeSpan.FromSeconds(30); // never expires during the test
            Invoke(window, "ApplyDisplayPreset_Click");
            AssertPrimary(primary, 1920, 1080, 120, 125, hdr: false);
            Assert.StartsWith("Display preset 'Remote': ", vm.StatusText);
            var prompt = window.PendingDisplayConfirmation;
            Assert.NotNull(prompt);
            Assert.True(prompt!.IsVisible);
            Assert.True(prompt.Topmost);
            Assert.True(display.CanRestore);
            Assert.StartsWith("Restore previous (before 'Remote', ", display.RestoreDescription);
            prompt.Revert(); Pump(window);
            Assert.Null(window.PendingDisplayConfirmation);
            Assert.False(prompt.IsVisible);
            AssertPrimary(primary, 3840, 2160, 60, 150, hdr: true);
            Assert.StartsWith("Display settings reverted: ", vm.StatusText);

            // 5) No answer before the countdown ends: reverted as well, and said so.
            Invoke(window, "ApplyDisplayPreset_Click");
            AssertPrimary(primary, 1920, 1080, 120, 125, hdr: false);
            window.PendingDisplayConfirmation!.Expire(); Pump(window);
            AssertPrimary(primary, 3840, 2160, 60, 150, hdr: true);
            Assert.StartsWith("Display settings reverted (no answer): ", vm.StatusText);

            // 6) Keep: the change stays, and Restore previous (button) still goes back.
            Invoke(window, "ApplyDisplayPreset_Click");
            window.PendingDisplayConfirmation!.Keep(); Pump(window);
            Assert.Null(window.PendingDisplayConfirmation);
            Assert.Equal("Display settings kept.", vm.StatusText);
            AssertPrimary(primary, 1920, 1080, 120, 125, hdr: false);
            Invoke(window, "RestoreDisplay_Click");
            AssertPrimary(primary, 3840, 2160, 60, 150, hdr: true);
            Assert.StartsWith("Restore previous display settings: ", vm.StatusText);

            // 7) Hotkeys (the same handler the global hotkeys call), with the prompt turned off.
            preset.ConfirmWithRevert = false;
            HandleHotkey(window, new HotkeySetting { Action = HotkeyAction.ApplyDisplayPreset, PresetId = preset.Id });
            Assert.Null(window.PendingDisplayConfirmation);
            AssertPrimary(primary, 1920, 1080, 120, 125, hdr: false);
            HandleHotkey(window, new HotkeySetting { Action = HotkeyAction.ApplyDisplayPreset, PresetId = preset.Id }); // already in place
            Assert.Null(window.PendingDisplayConfirmation);
            HandleHotkey(window, new HotkeySetting { Action = HotkeyAction.ApplyDisplayPreset, PresetId = "missing" });
            Assert.Equal("Display preset not found", vm.StatusText);
            HandleHotkey(window, new HotkeySetting { Action = HotkeyAction.RestoreDisplaySettings });
            AssertPrimary(primary, 3840, 2160, 60, 150, hdr: true);

            // 8) A failure is reported, not hidden: scale refused, the other changes stay.
            displays.FailScale = true;
            var failed = window.ApplyDisplayPreset(preset);
            Assert.True(failed.Failed > 0);
            Assert.Contains("failed", vm.StatusText);
            AssertPrimary(primary, 1920, 1080, 120, 150, hdr: false);
            displays.FailScale = false;
            window.RestoreDisplaySettings();
            AssertPrimary(primary, 3840, 2160, 60, 150, hdr: true);

            // 9) A newer apply replaces an unanswered prompt; closing WindowSlu with a prompt open reverts.
            preset.ConfirmWithRevert = true;
            window.ApplyDisplayPreset(preset);
            var first = window.PendingDisplayConfirmation!;
            var second = display.Service.Capture("Big");
            second.Entries[0].Width = 2560; second.Entries[0].Height = 1440; second.Entries[0].RefreshHz = 144;
            window.ApplyDisplayPreset(second); Pump(window);
            Assert.True(first.Kept);
            Assert.NotSame(first, window.PendingDisplayConfirmation);
            Assert.Equal(2560, primary.Width);
            window.PendingDisplayConfirmation!.Revert(); Pump(window);
            Assert.Equal(1920, primary.Width); // back to the first preset, which counted as kept
            primary.Width = 3840; primary.Height = 2160; primary.RefreshHz = 60; primary.Scale = 150; primary.HdrEnabled = true; // start over
            display.RefreshDisplays();

            // 10) Hotkey assignment for a display preset (hotkeys are off in an isolated host: saved, and said so).
            Assert.False(window.SetDisplayPresetHotkey(preset, "D"));
            Assert.Null(preset.HotKey);
            Assert.True(window.SetDisplayPresetHotkey(preset, MainWindow.HotkeyText(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt, System.Windows.Input.Key.D1)));
            Assert.Equal("Ctrl+Alt+D1", preset.HotKey);
            Assert.Contains("turn on global hotkeys in Settings", vm.StatusText);
            Assert.True(window.SetDisplayPresetHotkey(preset, null));
            Assert.Null(preset.HotKey);

            // 11) Delete with Undo.
            Invoke(window, "DeleteDisplayPreset_Click");
            Assert.Empty(display.Store.Presets);
            Assert.Null(display.SelectedPreset);
            Assert.Empty(display.EntryEditors);
            Invoke(window, "UndoDisplayPresetDelete_Click");
            Assert.Same(preset, Assert.Single(display.Store.Presets));
            Assert.Same(preset, display.SelectedPreset);
            Pump(window);

            // 12) English only on the Display tab.
            var scroll = (DependencyObject)window.FindName("DisplayTabScroll");
            foreach (var text in Visuals<TextBlock>(scroll).Select(t => t.Text))
                Assert.DoesNotContain(text, c => c is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿');

            // 13) Exit reverts an unanswered prompt and ignores a queued request to show the old window.
            window.ApplyDisplayPreset(preset);
            Assert.NotNull(window.PendingDisplayConfirmation);
            window.ExitApplication();
            window.ShowFromAnotherLaunch();
            Assert.False(window.IsVisible);
            Assert.Null(window.PendingDisplayConfirmation);
            AssertPrimary(primary, 3840, 2160, 60, 150, hdr: true);
        }
        finally
        {
            if (window.IsLoaded) window.Close();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void AssertPrimary(FakeDisplayPlatform.Monitor monitor, int width, int height, int hz, int scale, bool hdr)
    {
        Assert.Equal((width, height, hz, scale, hdr), (monitor.Width, monitor.Height, monitor.RefreshHz, monitor.Scale ?? 0, monitor.HdrEnabled));
    }

    private static void Invoke(MainWindow window, string method) => typeof(MainWindow)
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, new object[] { window, new RoutedEventArgs() });

    private static void HandleHotkey(MainWindow window, HotkeySetting setting) => typeof(MainWindow)
        .GetMethod("HandleHotkey", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, new object[] { setting });

    private static void Pump(Window window) { window.UpdateLayout(); window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); }

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T item) yield return item;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private sealed class NoWindows : WindowService
    {
        public override ObservableCollection<WindowInfo> GetAllWindows() => new(); // never enumerate user windows
    }
}
