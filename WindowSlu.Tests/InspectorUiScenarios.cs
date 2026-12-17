using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WindowSlu.Controls;
using WindowSlu.Models;
using WindowSlu.Services;
using WindowSlu.ViewModels;

namespace WindowSlu.Tests;

// Phase 2 layout: compact rows, the inspector, quick-jump search, toast and history.
// Shares the existing STA Application; operates only on dedicated hidden HWNDs and a temporary profile.
internal static class InspectorUiScenarios
{
    public static void Run(App app)
    {
        using var a = new NativeTestWindow(); using var b = new NativeTestWindow(); using var c = new NativeTestWindow();
        string directory = Path.Combine(Path.GetTempPath(), "WindowSlu.Inspector", Guid.NewGuid().ToString("N"));
        var native = new FixtureWindows();
        var window = new MainWindow(directory, false, native) { Title = "WindowSlu isolated inspector verification", Width = 525, Height = 700 };
        try
        {
            var vm = (MainViewModel)window.DataContext;
            var first = new WindowInfo { Handle = a.Handle, Title = "Fixture editor", ProcessName = "fixture", ProcessId = Environment.ProcessId };
            var second = new WindowInfo { Handle = b.Handle, Title = "Fixture viewer", ProcessName = "fixture" };
            var outside = new WindowInfo { Handle = c.Handle, Title = "Outside window", ProcessName = "other" };
            native.SetWindowPosition(a.Handle, 40, 40, 1000, 700);
            native.SetWindowPosition(b.Handle, 80, 80, 640, 480);
            native.SetWindowPosition(c.Handle, 120, 120, 500, 400);
            foreach (var item in new[] { first, second, outside }) { vm.Windows.Add(item); native.Items.Add(item); native.UpdateWindowPositionInfo(item); }
            var group = vm.GroupingService.CreateManualGroup("Inspector pair", new[] { first, second });
            vm.GroupingService.UpdateGroups(vm.Windows);
            window.Show(); Pump(window);
            app.UseTheme(Theme.Dark); Pump(window);
            var tree = (TreeView)window.FindName("WindowTreeView");
            Assert.Equal(WindowStyle.SingleBorderWindow, window.WindowStyle);
            Assert.Equal(ResizeMode.CanResize, window.ResizeMode);
            var area = SystemParameters.WorkArea;
            var settings = vm.SettingsService.Settings;
            settings.WindowLeft = area.Left - 7;
            settings.WindowTop = area.Top - 7;
            settings.WindowWidth = area.Width + 14;
            settings.WindowHeight = area.Height + 14;
            typeof(MainWindow).GetMethod("RestoreWindowPosition", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
            Pump(window);
            Assert.Equal(area.Left, window.Left, 0);
            Assert.Equal(area.Top, window.Top, 0);
            Assert.Equal(area.Width, window.Width, 0);
            Assert.Equal(area.Height, window.Height, 0);
            window.Width = 525; window.Height = 700; Pump(window);
            var single = vm.WindowGroups.Single(g => g.IsSingleAppWindow);
            var singleRow = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromItem(single);
            Assert.False(((Border)singleRow.Template.FindName("Bd", singleRow)).IsVisible);
            Assert.True(((TreeViewItem)singleRow.ItemContainerGenerator.ContainerFromItem(outside)).IsVisible);
            window.Width = 430; window.Height = 360;
            var groups = (Expander)window.FindName("GroupPanel");
            var bulk = (Expander)window.FindName("BulkPanel");
            groups.IsExpanded = bulk.IsExpanded = true;
            first.IsClickThrough = true; Pump(window);
            Assert.True(((Button)window.FindName("ReleaseAllClickThroughButton")).IsVisible);
            Assert.True(((ScrollViewer)window.FindName("WindowsToolbar")).ScrollableHeight > 0);
            Assert.True(tree.ActualHeight > 32);
            if (Environment.GetEnvironmentVariable("WINDOWSLU_RELIABILITY_RENDER_DIR") is { } compactPath)
                RenderEvidence(app, window, compactPath, "compact-recovery");
            first.IsClickThrough = false;
            groups.IsExpanded = bulk.IsExpanded = false;
            window.Width = 525; window.Height = 700; Pump(window);
            var groupItem = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromItem(group)!;
            groupItem.IsExpanded = true; Pump(window);
            var firstItem = (TreeViewItem)groupItem.ItemContainerGenerator.ContainerFromItem(first)!;
            var secondItem = (TreeViewItem)groupItem.ItemContainerGenerator.ContainerFromItem(second)!;
            var inspector = (FrameworkElement)window.FindName("WindowInspectorPanel");

            // 1) Rows and group headers are one line: no exact-value editors or text inputs in the tree.
            Assert.Empty(Visuals<IntegerEditor>(tree));
            Assert.All(Visuals<TextBox>(tree), box => Assert.Equal("RowOpacityText", box.Name));
            var row = Visuals<Grid>(firstItem).First(g => g.Name == "WindowRow");
            Assert.InRange(row.ActualHeight, 24, 36);
            var header = Visuals<Border>(groupItem).First(x => x.Name == "GroupHeaderCard");
            Assert.InRange(header.ActualHeight, 24, 44);
            Assert.Equal("100%", Badge(groupItem));

            // 2) Nothing selected: the inspector shows the guide, not editors or split buttons.
            Assert.Equal("None", vm.InspectorMode);
            Assert.False(((FrameworkElement)window.FindName("InspectorPanel")).IsVisible);
            Assert.False(inspector.IsVisible);
            Assert.False(((FrameworkElement)window.FindName("InspectorSplitPanel")).IsVisible);

            // 3) The row slider changes only its own window, without selecting it.
            var rowSlider = Visuals<Slider>(secondItem).Single(x => x.Name == "RowOpacitySlider");
            Assert.True(rowSlider.Focus());
            Slider.DecreaseLarge.Execute(null, rowSlider); Pump(window);
            Assert.InRange(native.GetTransparency(b.Handle), 89, 91);
            Assert.Equal(100, native.GetTransparency(a.Handle)); Assert.Equal(100, native.GetTransparency(c.Handle));
            Assert.Equal($"{second.Opacity}", Visuals<TextBox>(secondItem).Single(x => x.Name == "RowOpacityText").Text);
            Assert.Equal($"{second.Opacity}–100%", Badge(groupItem));

            // 4) The inspector follows the selection; a value typed for one window is never applied to the next.
            firstItem.IsSelected = true; Pump(window);
            Assert.Equal("Window", vm.InspectorMode);
            Assert.True(firstItem.IsAncestorOf(inspector));
            ((Button)window.FindName("RememberPosition")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var reloaded = new SettingsService(Path.Combine(directory, "settings.json"));
            Assert.Equal(1000, Assert.Single(reloaded.Settings.SavedPositions).Value.Width);
            native.SetWindowPosition(a.Handle, 90, 90, 600, 500);
            ((Button)window.FindName("RestorePosition")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1000, native.GetWindowPosition(a.Handle).Width);
            Assert.Equal(640, native.GetWindowPosition(b.Handle).Width);
            var popup = (System.Windows.Controls.Primitives.Popup)window.FindName("PointerMenu");
            void PressShortcut(IntPtr handle, bool down = true) => typeof(MainWindow)
                .GetMethod("ShowPointerMenu", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, new object[] { handle, down });
            void UpdateShortcut(bool down, int milliseconds, bool escape = false) => typeof(MainWindow)
                .GetMethod("UpdatePointerMenu", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, new object[] { down, escape, TimeSpan.FromMilliseconds(milliseconds) });

            PressShortcut(a.Handle, false); // a queued message delivered after key-up
            UpdateShortcut(true, 300);
            Assert.False(popup.IsOpen);
            PressShortcut(a.Handle);
            UpdateShortcut(true, 100);
            Assert.False(popup.IsOpen);
            UpdateShortcut(false, 125);
            UpdateShortcut(true, 300);
            Assert.False(popup.IsOpen);
            Assert.Equal(100, native.GetTransparency(a.Handle));

            PressShortcut(b.Handle);
            UpdateShortcut(true, 249);
            Assert.False(popup.IsOpen);
            PressShortcut(a.Handle); // a second physical press starts a new hold
            UpdateShortcut(true, 1);
            Assert.False(popup.IsOpen);
            UpdateShortcut(true, 250);
            Assert.True(popup.IsOpen);
            Assert.Same(first, popup.DataContext);
            UpdateShortcut(false, 270);
            Assert.False(popup.IsOpen);

            vm.SettingsService.Settings.PointerMenuStaysOpen = true;
            for (int i = 0; i < 20; i++)
            {
                PressShortcut(a.Handle, false); Pump(window);
                Assert.True(popup.IsOpen);
                UpdateShortcut(false, 0, escape: true); Pump(window);
                Assert.False(popup.IsOpen);
                Assert.IsNotType<WindowInfo>(popup.DataContext);
            }
            PressShortcut(a.Handle, false); Pump(window);
            Assert.True(popup.IsOpen);
            Assert.Same(first, popup.Child.GetValue(FrameworkElement.DataContextProperty));
            var quick = Visuals<Slider>(popup.Child).Single();
            Assert.Equal((10d, 100d), (quick.Minimum, quick.Maximum));
            var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(quick)!;
            int siblingOpacity = native.GetTransparency(b.Handle);
            var range = (System.Windows.Automation.Provider.IRangeValueProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.RangeValue)!;
            range.SetValue(70); Pump(window);
            Assert.InRange(native.GetTransparency(a.Handle), 69, 71);
            Assert.Equal(siblingOpacity, native.GetTransparency(b.Handle));
            Assert.Equal(100, native.GetTransparency(c.Handle));
            Assert.Equal(640, native.GetWindowPosition(b.Handle).Width);
            range.SetValue(100); Pump(window);
            Assert.True(quick.Focus());
            Slider.DecreaseLarge.Execute(null, quick); Pump(window);
            Assert.InRange(native.GetTransparency(a.Handle), 89, 91);
            Assert.Equal(100, native.GetTransparency(c.Handle));
            Slider.IncreaseLarge.Execute(null, quick); Pump(window);
            if (Environment.GetEnvironmentVariable("WINDOWSLU_RELIABILITY_RENDER_DIR") is { } renderPath)
                RenderEvidence(app, window, renderPath, "pointer-menu", (FrameworkElement)popup.Child);
            popup.IsOpen = false; Pump(window);
            vm.SettingsService.Settings.PointerMenuStaysOpen = false;
            ((Expander)window.FindName("SizePanel")).IsExpanded = true; Pump(window);
            var width = Visuals<IntegerEditor>(inspector).Single(x => Equals(x.Tag, "Width"));
            var number = (TextBox)width.FindName("NumberBox");
            Assert.Same(first, width.DataContext); Assert.Equal("1000", number.Text);
            number.Text = "777"; // typed, not applied
            secondItem.IsSelected = true; Pump(window);
            Assert.Same(second, width.DataContext);
            Assert.Equal("640", number.Text);
            ((Button)width.FindName("SetButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(640, native.GetWindowPosition(b.Handle).Width);
            Assert.Equal(1000, native.GetWindowPosition(a.Handle).Width);
            number.Text = "700"; ((Button)width.FindName("SetButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(window);
            Assert.Equal(700, native.GetWindowPosition(b.Handle).Width);
            Assert.Equal(1000, native.GetWindowPosition(a.Handle).Width);
            Assert.Equal(500, native.GetWindowPosition(c.Handle).Width);
            Assert.False(((FrameworkElement)window.FindName("InspectorSplitPanel")).IsVisible);

            // 5) A selected group shows its opacity and size settings in the inspector.
            groupItem.IsSelected = true; Pump(window);
            Assert.Equal("Group", vm.InspectorMode);
            Assert.False(inspector.IsVisible);
            var groupPanel = (FrameworkElement)window.FindName("GroupInspectorPanel");
            Assert.True(groupPanel.IsVisible);
            Assert.Same(group, Visuals<IntegerEditor>(groupPanel).Single().DataContext);
            Assert.True(((Button)window.FindName("SplitSideBySideButton")).IsEnabled);

            // Extra controls stay inside the selected row at both widths.
            foreach (var widthDip in new[] { 525, 1200 })
            {
                window.Width = widthDip; Pump(window);
                Assert.True(groupItem.IsAncestorOf(groupPanel));
                Assert.True(tree.ActualWidth <= 850);
            }
            window.Width = 525; Pump(window);

            // 7) Quick jump: results only while searching; Enter selects the window in the tree.
            var search = (TextBox)window.FindName("WindowFilterTextBox");
            var results = (FrameworkElement)window.FindName("SearchResultsPanel");
            var list = tree;
            Assert.False(results.IsVisible);
            search.Focus(); search.Text = "viewer"; Pump(window);
            Assert.True(results.IsVisible);
            Assert.StartsWith("1 match", vm.SearchResultSummary);
            PressKey(search, System.Windows.Input.Key.Enter); Pump(window);
            secondItem = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromItem(second); Assert.True(secondItem.IsSelected); Assert.Same(second, vm.SelectedWindow);
            Assert.True(secondItem.IsKeyboardFocusWithin);
            search.Focus(); PressKey(search, System.Windows.Input.Key.Down); Pump(window);
            Assert.True(list.IsKeyboardFocusWithin); Assert.Same(second, list.SelectedItem);
            // The periodic refresh keeps the selected result and the inspector target.
            Wait(vm.RefreshWindowList(), window);
            Assert.Same(second, list.SelectedItem); Assert.Same(second, vm.SelectedWindow);
            search.Text = "no such window"; Pump(window);
            Assert.Equal("No matching windows.", vm.SearchResultSummary);
            Assert.Null(vm.SelectedWindow);
            search.Focus(); PressKey(search, System.Windows.Input.Key.Escape); Pump(window);
            Assert.Equal(string.Empty, search.Text); Assert.False(results.IsVisible);

            groupItem = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromItem(group);
            // 8) Results appear as a toast and in the history; failures offer details, deletions offer undo.
            int before = vm.History.Count;
            groupItem.IsSelected = true; Pump(window);
            ((Button)window.FindName("GroupSizeApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(window);
            Assert.Equal(before + 1, vm.History.Count);
            Assert.StartsWith("Group resize: 2 succeeded", vm.History.Toast!.Message);
            Assert.False(vm.History.Toast.IsFailure);
            Assert.True(((FrameworkElement)window.FindName("ToastPanel")).IsVisible);
            Assert.False(((FrameworkElement)window.FindName("ToastDetailsButton")).IsVisible);

            native.RejectHandle = b.Handle;
            group.SizeWidthText = "900";
            ((Button)window.FindName("GroupSizeApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(window);
            native.RejectHandle = IntPtr.Zero;
            var failure = vm.History.Toast!;
            Assert.True(failure.IsFailure); Assert.Contains("1 failed", failure.Message);
            Assert.Contains(second.Title, failure.Details);
            Assert.True(((FrameworkElement)window.FindName("ToastDetailsButton")).IsVisible);
            Assert.False(((FrameworkElement)window.FindName("HistoryPanel")).IsVisible);
            ((Button)window.FindName("ToastDetailsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(window);
            Assert.True(((FrameworkElement)window.FindName("HistoryPanel")).IsVisible);
            Assert.Contains(Visuals<TextBlock>((ItemsControl)window.FindName("HistoryList")), t => t.Text == failure.Details);
            Assert.Equal($"History ({vm.History.Count})", ((Button)window.FindName("HistoryToggleButton")).Content);
            string? output = Environment.GetEnvironmentVariable("WINDOWSLU_RELIABILITY_RENDER_DIR");
            if (output != null) RenderEvidence(app, window, output, "history-failure");
            ((Button)window.FindName("HistoryToggleButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(window);
            Assert.False(vm.History.IsPanelOpen);

            // A selection hint is not an operation: no toast, no history entry.
            var tabs = (TabControl)window.FindName("MainTabs");
            tabs.SelectedIndex = 1; Pump(window);
            var picker = (ComboBox)window.FindName("PresetComboBox");
            var preset = vm.PresetService.CreatePreset("Inspector undo preset");
            int beforeHint = vm.History.Count;
            picker.SelectedItem = preset; Pump(window);
            Assert.Equal(beforeHint, vm.History.Count);
            Invoke(window, "DeletePreset_Click"); Pump(window);
            Assert.DoesNotContain(preset, vm.PresetService.Presets);
            Assert.True(vm.History.Toast!.CanUndo);
            var undo = (Button)window.FindName("ToastUndoButton");
            Assert.True(undo.IsVisible);
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(window);
            Assert.Contains(preset, vm.PresetService.Presets);
            Assert.StartsWith("Restored preset", vm.History.Latest!.Message);
            Assert.False(vm.History.Records[1].CanUndo); // the deletion entry offers undo only once

            // Each history Undo restores its own deletion, not the latest one; a stale entry restores nothing.
            var olderPreset = vm.PresetService.CreatePreset("Older deleted preset");
            var newerPreset = vm.PresetService.CreatePreset("Newer deleted preset");
            picker.SelectedItem = olderPreset; Invoke(window, "DeletePreset_Click"); Pump(window);
            var olderRecord = vm.History.Latest!;
            picker.SelectedItem = newerPreset; Invoke(window, "DeletePreset_Click"); Pump(window);
            var newerRecord = vm.History.Latest!;
            Assert.Contains("Older deleted preset", olderRecord.Message);
            Assert.True(olderRecord.RunUndo()); Pump(window);
            Assert.Contains(olderPreset, vm.PresetService.Presets);
            Assert.DoesNotContain(newerPreset, vm.PresetService.Presets);
            Invoke(window, "UndoPresetDelete_Click"); Pump(window); // the Presets tab's Undo: latest remaining deletion
            Assert.Contains(newerPreset, vm.PresetService.Presets);
            int presetCount = vm.PresetService.Presets.Count;
            Assert.True(newerRecord.RunUndo()); Pump(window);
            Assert.Equal(presetCount, vm.PresetService.Presets.Count);
            Assert.Equal("Preset 'Newer deleted preset' was already restored.", vm.History.Latest!.Message);

            if (output != null)
            {
                foreach (var theme in new[] { Theme.Dark, Theme.Light })
                foreach (int size in new[] { 525, 800 })
                {
                    app.UseTheme(theme); window.Width = size; window.Height = 700; tabs.SelectedIndex = 0; Pump(window);
                    vm.History.DismissToast();
                    tree.Focus(); ClearSelection(tree); vm.SelectedWindow = null; vm.SelectedGroup = null; Pump(window);
                    RenderEvidence(app, window, output, $"{size}x700-Inspector-empty-{theme}");
                    groupItem = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromItem(group);
                    groupItem.IsExpanded = true; Pump(window);
                    firstItem = (TreeViewItem)groupItem.ItemContainerGenerator.ContainerFromItem(first);
                    ((Expander)window.FindName("SizePanel")).IsExpanded = false;
                    firstItem.IsSelected = true; Pump(window);
                    RenderEvidence(app, window, output, $"{size}x700-Inspector-window-{theme}");
                    groupItem.IsSelected = true; Visuals<ScrollViewer>(tree).First().ScrollToTop(); Pump(window);
                    RenderEvidence(app, window, output, $"{size}x700-Inspector-group-{theme}");
                    search.Text = "fixture"; Pump(window);
                    vm.StatusText = "Group resize: 1 succeeded, 1 failed, 0 unmatched, 0 ambiguous";
                    vm.OperationDetails = $"'{second.Title}': actual 700 x 480 px"; Pump(window);
                    RenderEvidence(app, window, output, $"{size}x700-Search-and-toast-{theme}");
                    search.Text = string.Empty; Pump(window);
                }
                app.UseTheme(Theme.Dark); window.Width = 525;
            }
            tabs.SelectedIndex = 0;
            for (int i = 0; i < 150; i++)
                vm.Windows.Add(new WindowInfo { Handle = new IntPtr(1_000_000 + i), ProcessName = $"Load{i}", Title = $"Load window {i}" });
            vm.GroupingService.UpdateGroups(vm.Windows);
            Pump(window);
            search.Text = "Load window 149"; Pump(window);
            Assert.Single(tree.Items.Cast<object>());
            search.Text = string.Empty;
            vm.SettingsService.Settings.PointerMenuStaysOpen = true;
            Assert.False(popup.StaysOpen); // WPF dismisses on outside click in both modes.
            using (var closing = new NativeTestWindow())
            {
                vm.Windows.Add(new WindowInfo { Handle = closing.Handle, ProcessId = Environment.ProcessId, Title = "Closing window", ProcessName = "closing" });
                PressShortcut(closing.Handle);
                Assert.True(popup.IsOpen);
            }
            typeof(MainWindow).GetMethod("CheckPointerMenu", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, new object[] { window, EventArgs.Empty });
            Assert.False(popup.IsOpen);
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static string Badge(TreeViewItem groupItem) => Visuals<TextBlock>(groupItem).First(x => x.Name == "GroupOpacityBadge").Text;

    internal static void PressKey(UIElement target, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
    }

    private static void ClearSelection(ItemsControl parent)
    {
        foreach (var item in parent.Items)
            if (parent.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem container) { container.IsSelected = false; ClearSelection(container); }
    }

    private static void Invoke(MainWindow window, string method) => typeof(MainWindow)
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, new object[] { window, new RoutedEventArgs() });

    private static void RenderEvidence(App app, MainWindow window, string output, string name, FrameworkElement? surface = null)
    {
        Directory.CreateDirectory(output);
        var content = surface ?? (FrameworkElement)window.Content;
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
        public override ObservableCollection<WindowInfo> GetAllWindows() => new(Items); // never enumerate user windows
        public override bool SetWindowSize(IntPtr handle, int width, int height) => handle != RejectHandle && base.SetWindowSize(handle, width, height);
    }
}
