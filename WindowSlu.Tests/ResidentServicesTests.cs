using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Input;
using System.Windows.Threading;
using WindowSlu.Models;
using WindowSlu.Services;

namespace WindowSlu.Tests;

// Phase 3 services: start with Windows (memory store only, the registry is never touched),
// the close-to-tray decision, the event-driven refresh and the emergency hotkey default.
[Collection("Native desktop")]
public class ResidentServicesTests
{
    private const string Exe = @"C:\Apps\WindowSlu\WindowSlu.exe";

    [Fact]
    public void StartupRegistrationReflectsTheStoreAndReportsFailures()
    {
        var store = new MemoryStartupStore();
        var startup = new StartupRegistration(store, Exe);
        Assert.Equal(StartupState.NotRegistered, startup.State);
        Assert.Equal("Does not start with Windows.", startup.Describe());

        Assert.True(startup.SetEnabled(true, out var message));
        Assert.Equal($"\"{Exe}\"", store.Value);
        Assert.Equal(StartupState.Registered, startup.State);
        Assert.Equal("Start with Windows: on (this copy).", message);

        // Another copy (an old publish folder) is not reported as "on" for this copy.
        store.Value = "\"D:\\Old\\WindowSlu.exe\" --tray";
        Assert.Equal(StartupState.OtherCopy, startup.State);
        Assert.Contains("D:\\Old\\WindowSlu.exe", startup.Describe());
        store.Value = Exe.ToUpperInvariant(); // unquoted, other case: still this copy
        Assert.Equal(StartupState.Registered, startup.State);

        // A refused write keeps the stored value and says so instead of throwing.
        store.FailWrites = true;
        Assert.False(startup.SetEnabled(false, out message));
        Assert.StartsWith("Could not change start with Windows", message);
        Assert.Equal(StartupState.Registered, startup.State);
        store.FailWrites = false;
        Assert.True(startup.SetEnabled(false, out message));
        Assert.Null(store.Value);
        Assert.Equal(StartupState.NotRegistered, startup.State);

        Assert.False(new StartupRegistration(store, null).SetEnabled(true, out message));
        Assert.StartsWith("Cannot find", message);
        Assert.Null(store.Value);
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Run", RegistryStartupStore.RunKeyPath);
    }

    [Theory]
    [InlineData("\"C:\\A B\\WindowSlu.exe\" --minimized", "C:\\A B\\WindowSlu.exe")]
    [InlineData("C:\\Apps\\WindowSlu.exe --x", "C:\\Apps\\WindowSlu.exe")]
    [InlineData("  \"C:\\x.exe\"  ", "C:\\x.exe")]
    public void StartupCommandPathIsParsed(string command, string expected) => Assert.Equal(expected, StartupRegistration.PathOf(command));

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(false, false, true, false)] // setting off: × exits as before
    [InlineData(true, true, true, false)]   // tray Exit / sign-out: really exit
    [InlineData(true, false, false, false)] // no tray icon: hiding would leave no way back
    public void CloseButtonHidesToTrayOnlyWhenSafe(bool closeToTray, bool exiting, bool trayAvailable, bool hides) =>
        Assert.Equal(hides, MainWindow.ShouldHideOnClose(closeToTray, exiting, trayAvailable));

    [Fact]
    public void EmergencyReleaseHotkeyIsAppendedWithoutChangingSavedAssignments()
    {
        Assert.Equal(7, (int)HotkeyAction.ApplyPreset); // saved numbers keep their meaning
        string directory = Path.Combine(Path.GetTempPath(), "WindowSlu.Resident", Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "settings.json");
        try
        {
            var fresh = new SettingsService(path);
            var release = Assert.Single(fresh.Settings.HotkeySettings, h => h.Action == HotkeyAction.ReleaseAllClickThrough);
            Assert.Equal("Ctrl+Alt+Shift+Escape", release.Keys);
            Assert.False(fresh.Settings.CloseToTray);
            Assert.False(fresh.Settings.StartMinimized);

            // An older profile without the row, with its own key for another action.
            fresh.Settings.HotkeySettings.RemoveAll(h => h.Action == HotkeyAction.ReleaseAllClickThrough);
            fresh.Settings.HotkeySettings[0].Key = Key.PageUp;
            Assert.True(fresh.SaveSettings());
            string saved = File.ReadAllText(path);
            var migrated = new SettingsService(path).Settings.HotkeySettings;
            Assert.Equal(saved, File.ReadAllText(path)); // loading does not rewrite the file
            Assert.Equal(Key.PageUp, migrated[0].Key);
            Assert.Equal(HotkeyAction.ReleaseAllClickThrough, migrated[^1].Action);
            Assert.Equal(7, migrated.Count);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void WindowEventsAreFilteredAndBurstsBecomeOneRefresh()
    {
        RunSta(() =>
        {
            var watcher = new WindowEventWatcher(() => { }, Dispatcher.CurrentDispatcher)
            {
                Delay = TimeSpan.FromMilliseconds(50), MinInterval = TimeSpan.Zero,
                IsRelevant = _ => true, IsKnown = _ => false
            };
            var window = new IntPtr(0x1234);
            watcher.OnEvent(WindowEventWatcher.EVENT_OBJECT_SHOW, window, -4, 0);     // not the window object (caret, cursor ...)
            watcher.OnEvent(WindowEventWatcher.EVENT_OBJECT_SHOW, window, 0, 3);      // a child element
            watcher.OnEvent(WindowEventWatcher.EVENT_OBJECT_DESTROY, window, 0, 0);   // never listed
            watcher.OnEvent(WindowEventWatcher.EVENT_OBJECT_SHOW, IntPtr.Zero, 0, 0);
            Assert.Equal(0, watcher.AcceptedEvents);

            for (int i = 0; i < 5; i++) watcher.OnEvent(WindowEventWatcher.EVENT_OBJECT_NAMECHANGE, window, 0, 0);
            watcher.OnEvent(WindowEventWatcher.EVENT_SYSTEM_FOREGROUND, window, 0, 0);
            PumpFor(TimeSpan.FromMilliseconds(300));
            Assert.Equal(6, watcher.AcceptedEvents);
            Assert.Equal(1, watcher.RefreshCount);

            // Right after a refresh, the next one waits for the minimum interval.
            watcher.MinInterval = TimeSpan.FromMilliseconds(600);
            watcher.IsRelevant = _ => false;
            watcher.OnEvent(WindowEventWatcher.EVENT_OBJECT_CREATE, window, 0, 0);
            Assert.Equal(6, watcher.AcceptedEvents);
            watcher.IsKnown = _ => true;
            watcher.OnEvent(WindowEventWatcher.EVENT_OBJECT_DESTROY, window, 0, 0);
            PumpFor(TimeSpan.FromMilliseconds(250));
            Assert.Equal(1, watcher.RefreshCount);
            PumpFor(TimeSpan.FromMilliseconds(700));
            Assert.Equal(2, watcher.RefreshCount);
        });
    }

    [Fact]
    public void RealWindowCreationTriggersARefreshInThisProcessOnly()
    {
        RunSta(() =>
        {
            int refreshed = 0;
            using var watcher = new WindowEventWatcher(() => refreshed++, Dispatcher.CurrentDispatcher) { Delay = TimeSpan.FromMilliseconds(30), MinInterval = TimeSpan.Zero };
            // Limited to the test process, so no other application's windows are observed.
            Assert.True(watcher.Start((uint)Environment.ProcessId, skipOwnProcess: false));
            Assert.True(watcher.IsRunning);
            using (var created = new NativeTestWindow()) { }
            var clock = Stopwatch.StartNew();
            while (refreshed == 0 && clock.Elapsed < TimeSpan.FromSeconds(5)) PumpFor(TimeSpan.FromMilliseconds(50));
            Assert.True(refreshed >= 1, "Creating a window did not refresh the list.");
            watcher.Stop();
            Assert.False(watcher.IsRunning);
        });
    }

    private static void PumpFor(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = duration };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception ex) { error = ex; } finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA test did not finish.");
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
    }
}
