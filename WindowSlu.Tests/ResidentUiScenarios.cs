using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WindowSlu.Models;
using WindowSlu.Services;
using WindowSlu.ViewModels;

namespace WindowSlu.Tests;

// Phase 3 in the window: emergency click-through release, start with Windows and tray settings,
// and refresh requests that arrive during a refresh. Dedicated hidden HWNDs and a temporary profile only.
internal static class ResidentUiScenarios
{
    public static void Run(App app)
    {
        using var a = new NativeTestWindow(); using var b = new NativeTestWindow(); using var unmanaged = new NativeTestWindow();
        string directory = Path.Combine(Path.GetTempPath(), "WindowSlu.Resident", Guid.NewGuid().ToString("N"));
        var native = new FixtureWindows();
        var window = new MainWindow(directory, false, native) { Title = "WindowSlu isolated resident verification", Width = 525, Height = 700 };
        try
        {
            var vm = (MainViewModel)window.DataContext;
            var first = new WindowInfo { Handle = a.Handle, Title = "Fixture overlay", ProcessName = "fixture" };
            var second = new WindowInfo { Handle = b.Handle, Title = "Fixture notes", ProcessName = "fixture" };
            foreach (var item in new[] { first, second }) { vm.Windows.Add(item); native.Items.Add(item); }
            window.Show(); Pump(window);

            // 0) An isolated host never registers anything: memory store, no window-event hooks.
            Assert.IsType<MemoryStartupStore>(window.Startup.Store);
            Assert.Null(vm.EventWatcher);

            // 1) A refresh requested while one runs is not dropped: exactly one more follows.
            native.Gate = new ManualResetEventSlim(false); native.Calls = 0;
            var running = vm.RefreshWindowList();
            var requested = vm.RefreshWindowList();
            Assert.True(requested.IsCompleted);
            native.Gate.Set();
            Wait(running, window);
            Assert.Equal(2, native.Calls);
            native.Gate = null;

            // 2) Emergency release (the hotkey path; the tray item calls the same method).
            foreach (var handle in new[] { a.Handle, b.Handle, unmanaged.Handle }) Assert.True(native.SetClickThrough(handle, true));
            first.IsClickThrough = second.IsClickThrough = true;
            HandleHotkey(window, new HotkeySetting { Action = HotkeyAction.ReleaseAllClickThrough });
            vm.CommitReport();
            Assert.False(native.IsClickThrough(a.Handle)); Assert.False(native.IsClickThrough(b.Handle));
            Assert.False(first.IsClickThrough); Assert.False(second.IsClickThrough);
            Assert.True(native.IsClickThrough(unmanaged.Handle)); // not in WindowSlu's list: untouched
            Assert.Equal("Release click-through: 2 succeeded, 0 failed, 0 unmatched, 0 ambiguous", vm.History.Latest!.Message);
            Assert.False(vm.History.Latest.IsFailure);
            HandleHotkey(window, new HotkeySetting { Action = HotkeyAction.ReleaseAllClickThrough });
            vm.CommitReport();
            Assert.Equal("Release click-through: no managed window was click-through.", vm.History.Latest!.Message);
            // Use the real menu items without registering a shell icon or affecting other apps.
            var tray = (ContextMenu)typeof(MainWindow).GetMethod("CreateTrayMenu",
                BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
            void Choose(string header) => tray.Items.OfType<MenuItem>().Single(x => Equals(x.Header, header))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            first.IsClickThrough = true; // Already cleared externally, stale in the list.
            Assert.True(native.SetClickThrough(b.Handle, true));
            Choose("Release all click-through");
            Assert.False(first.IsClickThrough);
            Assert.False(native.IsClickThrough(b.Handle));
            Assert.True(native.IsClickThrough(unmanaged.Handle));
            Assert.True(native.SetTransparency(a.Handle, 50));
            Choose("Reset all to 100%");
            Assert.Equal(100, native.GetTransparency(a.Handle));
            Assert.Equal(100, first.Opacity);
            // A window that refuses: reported as a failure with its title, and its shown state is the actual one.
            Assert.True(native.SetClickThrough(b.Handle, true)); native.RejectHandle = b.Handle;
            window.ReleaseAllClickThrough(); vm.CommitReport();
            Assert.True(vm.History.Latest!.IsFailure);
            Assert.Contains("'Fixture notes' is still click-through", vm.History.Latest.Details);
            Assert.True(second.IsClickThrough);
            native.RejectHandle = IntPtr.Zero; window.ReleaseAllClickThrough();
            Assert.True(native.SetClickThrough(unmanaged.Handle, false));

            // 3) Start with Windows: the check box shows the store's actual state.
            var tabs = (TabControl)window.FindName("MainTabs");
            tabs.SelectedIndex = ReliabilityUiScenarios.SettingsTab; Pump(window);
            var startCheck = (CheckBox)window.FindName("StartWithWindowsCheck");
            var startStatus = (TextBlock)window.FindName("StartupStatusText");
            var store = (MemoryStartupStore)window.Startup.Store;
            Assert.False(startCheck.IsChecked); Assert.Equal("Does not start with Windows.", startStatus.Text);
            Click(startCheck, true); vm.CommitReport();
            Assert.Equal($"\"{Environment.ProcessPath}\"", store.Value);
            Assert.True(startCheck.IsChecked);
            Assert.Equal("Starts with Windows for this user (this copy).", startStatus.Text);
            Assert.Equal("Start with Windows: on (this copy).", vm.History.Latest!.Message);
            store.FailWrites = true;
            Click(startCheck, false); vm.CommitReport();
            Assert.True(startCheck.IsChecked); // still registered: the box does not pretend otherwise
            Assert.True(vm.History.Latest!.IsFailure);
            Assert.StartsWith("Could not change start with Windows", vm.History.Latest.Message);
            store.FailWrites = false;
            Click(startCheck, false);
            Assert.Null(store.Value); Assert.False(startCheck.IsChecked);

            // 4) Tray preferences are saved at once and survive a restart.
            var closeToTray = (CheckBox)window.FindName("CloseToTrayCheck");
            var startHidden = (CheckBox)window.FindName("StartMinimizedCheck");
            Click(closeToTray, true); Click(startHidden, true);
            var reloaded = new SettingsService(Path.Combine(directory, "settings.json")).Settings;
            Assert.True(reloaded.CloseToTray); Assert.True(reloaded.StartMinimized);
            Assert.Contains("hides to the tray", vm.StatusText);
            Assert.True(window.IsVisible); // an isolated host does not hide itself at startup or apply it later

            string? output = Environment.GetEnvironmentVariable("WINDOWSLU_RELIABILITY_RENDER_DIR");
            if (output != null)
            {
                Click(startCheck, true);
                var scroll = Visuals<ScrollViewer>((DependencyObject)tabs.SelectedContent).First();
                foreach (var theme in new[] { Theme.Dark, Theme.Light })
                foreach (int size in new[] { 525, 800 })
                {
                    app.UseTheme(theme); window.Width = size; window.Height = 700; Pump(window);
                    var header = Visuals<TextBlock>(scroll).First(t => t.Text == "Tray and startup");
                    scroll.ScrollToVerticalOffset(header.TranslatePoint(new Point(0, 0), (UIElement)scroll.Content).Y - 8); Pump(window);
                    RenderEvidence(window, output, $"{size}x700-Settings-tray-{theme}");
                }
                app.UseTheme(Theme.Dark); window.Width = 525;
            }

            // 5) Without a tray icon, the close button really closes even with "hide to tray" on.
            window.Close(); Pump(window);
            Assert.False(window.IsVisible);
            Assert.False(window.IsLoaded);
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void HandleHotkey(MainWindow window, HotkeySetting setting) => typeof(MainWindow)
        .GetMethod("HandleHotkey", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, new object[] { setting });

    private static void Click(CheckBox box, bool value)
    {
        box.IsChecked = value;
        box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Pump(Window.GetWindow(box)!);
    }

    private static void RenderEvidence(MainWindow window, string output, string name)
    {
        Directory.CreateDirectory(output);
        var content = (FrameworkElement)window.Content;
        content.UpdateLayout();
        int width = (int)Math.Ceiling(content.ActualWidth), height = (int)Math.Ceiling(content.ActualHeight);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen()) context.DrawRectangle(new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, width, height) }, null, new Rect(0, 0, width, height));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(drawing);
        using var file = File.Create(Path.Combine(output, name + ".png"));
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Save(file);
    }

    private static void Wait(Task task, Window window)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
        Pump(window);
    }

    private static void Pump(Window window) { window.UpdateLayout(); window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); }

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T item) yield return item;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private sealed class FixtureWindows : WindowService
    {
        public ObservableCollection<WindowInfo> Items { get; } = new();
        public IntPtr RejectHandle { get; set; }
        public ManualResetEventSlim? Gate { get; set; }
        public int Calls;
        public override ObservableCollection<WindowInfo> GetAllWindows() // never enumerate user windows
        {
            Interlocked.Increment(ref Calls);
            Gate?.Wait(TimeSpan.FromSeconds(10));
            return new(Items);
        }
        public override bool SetClickThrough(IntPtr handle, bool enabled) => handle != RejectHandle && base.SetClickThrough(handle, enabled);
    }
}
