using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WindowSlu.Models;
using WindowSlu.Services;
using WindowSlu.ViewModels;

namespace WindowSlu.Tests;

// Shares the existing STA Application; operates only on dedicated hidden HWNDs and a temporary profile.
internal static class ReliabilityUiScenarios
{
    /// <summary>Tab order: Windows, Presets, Layouts, Display, Settings, Help, About.</summary>
    public const int SettingsTab = 4;
    private const string LegacyProfile = """
        { "theme": "Light", "hotkeys_enabled": false, "hotkey_settings": [
          { "Action": 2, "Keys": "Ctrl+Alt+Up", "Parameter": 5, "IsEnabled": true, "Key": 24, "Modifiers": 3 },
          { "Action": 3, "Keys": "Ctrl+Alt+Down", "Parameter": 5, "IsEnabled": true, "Key": 26, "Modifiers": 3 },
          { "Action": 4, "Keys": "Ctrl+Alt+T", "Parameter": 0, "IsEnabled": true, "Key": 63, "Modifiers": 3 },
          { "Action": 5, "Keys": "Ctrl+Alt+C", "Parameter": 0, "IsEnabled": true, "Key": 46, "Modifiers": 3 },
          { "Action": 6, "Keys": "Ctrl+Alt+Shift+A", "Parameter": 80, "IsEnabled": true, "Key": 44, "Modifiers": 7 } ] }
        """;

    public static void Run(App app)
    {
        using var a = new NativeTestWindow(); using var b = new NativeTestWindow(); using var c = new NativeTestWindow();
        string directory = Path.Combine(Path.GetTempPath(), "WindowSlu.Reliability", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string settingsPath = Path.Combine(directory, "settings.json");
        File.WriteAllText(settingsPath, LegacyProfile);
        var originalReader = app.Themes.ReadSystemTheme;
        var system = Theme.Dark;
        app.Themes.ReadSystemTheme = () => system;
        var native = new FixtureWindows();
        var window = new MainWindow(directory, false, native) { Title = "WindowSlu isolated reliability verification", Width = 525, Height = 700 };
        try
        {
            var vm = (MainViewModel)window.DataContext;
            var first = new WindowInfo { Handle = a.Handle, Title = "Fixture editor", ProcessName = "fixture" };
            var second = new WindowInfo { Handle = b.Handle, Title = "Fixture viewer", ProcessName = "fixture" };
            var outside = new WindowInfo { Handle = c.Handle, Title = "Outside fixture", ProcessName = "other" };
            native.SetWindowPosition(a.Handle, 40, 40, 1000, 700);
            native.SetWindowPosition(b.Handle, 80, 80, 640, 480);
            native.SetWindowPosition(c.Handle, 120, 120, 500, 400);
            foreach (var item in new[] { first, second, outside }) { vm.Windows.Add(item); native.Items.Add(item); native.UpdateWindowPositionInfo(item); }
            var group = vm.GroupingService.CreateManualGroup("Fixture pair", new[] { first, second });
            vm.GroupingService.UpdateGroups(vm.Windows);
            window.Show(); Pump(window);
            var tabs = (TabControl)window.FindName("MainTabs");

            // 1) The saved explicit theme is applied and Windows changes do not override it.
            Assert.Equal(ThemePreference.Light, app.Themes.Mode);
            Assert.Equal(Theme.Light, app.Themes.EffectiveTheme);
            Assert.True(((RadioButton)window.FindName("ThemeLightRadio")).IsChecked);
            Assert.False(app.Themes.OnSystemPreferenceChanged());
            Assert.Equal(Theme.Light, app.Themes.EffectiveTheme);
            Assert.Equal("Light", File.Exists(settingsPath) ? new SettingsService(settingsPath).Settings.Theme : null);

            ((RadioButton)window.FindName("ThemeSystemRadio")).IsChecked = true; Pump(window);
            Assert.Equal(ThemePreference.System, app.Themes.Mode);
            Assert.Equal(Theme.Dark, app.Themes.EffectiveTheme);
            Assert.Equal("System", new SettingsService(settingsPath).Settings.Theme);
            system = Theme.Light;
            Assert.True(app.Themes.OnSystemPreferenceChanged()); Pump(window);
            Assert.Equal(Theme.Light, app.Themes.EffectiveTheme);
            Assert.Equal("Following Windows (currently Light).", ((TextBlock)window.FindName("ThemeStatusText")).Text);
            ((Button)window.FindName("ThemeToggleButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(window);
            Assert.Equal(ThemePreference.Dark, app.Themes.Mode);
            Assert.True(((RadioButton)window.FindName("ThemeDarkRadio")).IsChecked);
            Assert.Equal("Dark", new SettingsService(settingsPath).Settings.Theme);
            system = Theme.Light; app.Themes.OnSystemPreferenceChanged();
            Assert.Equal(Theme.Dark, app.Themes.EffectiveTheme);
            Assert.Equal(1, app.Resources.MergedDictionaries.Count(d => d.Source?.OriginalString.Contains("Theme.xaml") == true));

            // 2) The selected row is visible in both palettes, in the tree and in the search list.
            tabs.SelectedIndex = 0; Pump(window);
            var tree = (TreeView)window.FindName("WindowTreeView");
            var groupItem = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromItem(group)!;
            groupItem.IsExpanded = true; Pump(window);
            var firstItem = (TreeViewItem)groupItem.ItemContainerGenerator.ContainerFromItem(first)!;
            var secondItem = (TreeViewItem)groupItem.ItemContainerGenerator.ContainerFromItem(second)!;
            foreach (var theme in new[] { Theme.Dark, Theme.Light })
            {
                app.UseTheme(theme); Pump(window);
                var selected = (SolidColorBrush)app.FindResource("SelectedItemBackground");
                var accent = (SolidColorBrush)app.FindResource("SelectedItemAccent");
                firstItem.IsSelected = true; Pump(window);
                Assert.Same(first, vm.SelectedWindow);
                var row = (Border)firstItem.Template.FindName("Bd", firstItem);
                Assert.Equal(selected.Color, ((SolidColorBrush)row.Background).Color);
                Assert.NotEqual(0, ((SolidColorBrush)row.Background).Color.A);
                Assert.Equal(accent.Color, ((SolidColorBrush)row.BorderBrush).Color);
                Assert.True(Contrast((SolidColorBrush)app.FindResource("ForegroundColor"), selected) >= 4.5, $"{theme} selected text contrast");
                // Captions such as "Actual: 100 %" stay readable on a selected row.
                Assert.True(Contrast((SolidColorBrush)app.FindResource("MutedForegroundColor"), selected) >= 4.5, $"{theme} selected caption contrast");
                var other = (Border)secondItem.Template.FindName("Bd", secondItem);
                Assert.NotEqual(selected.Color, (other.Background as SolidColorBrush)?.Color);

                groupItem.IsSelected = true; Pump(window);
                Assert.Same(group, vm.SelectedGroup);
                var card = Visuals<Border>(groupItem).First(x => x.Name == "GroupHeaderCard");
                Assert.Equal(selected.Color, ((SolidColorBrush)card.Background).Color);
                Assert.Equal(accent.Color, ((SolidColorBrush)card.BorderBrush).Color);

                var tabHeader = (TabItem)tabs.SelectedItem;
                var tabBorder = (Border)tabHeader.Template.FindName("Border", tabHeader);
                Assert.True(Contrast((SolidColorBrush)tabHeader.Foreground, (SolidColorBrush)tabBorder.Background) >= 4.5, $"{theme} selected tab header contrast");

                vm.WindowFilterText = "fixture"; Pump(window);
                var match = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromItem(outside);
                match.IsSelected = true; Pump(window);
                var selectedRow = (Border)match.Template.FindName("Bd", match);
                Assert.Equal(selected.Color, ((SolidColorBrush)selectedRow.Background).Color);
                vm.WindowFilterText = string.Empty; Pump(window);
                groupItem = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromItem(group);
                groupItem.IsExpanded = true; Pump(window);
                firstItem = (TreeViewItem)groupItem.ItemContainerGenerator.ContainerFromItem(first);
                secondItem = (TreeViewItem)groupItem.ItemContainerGenerator.ContainerFromItem(second);
            }

            // 3) Group size inputs (in the inspector while the group is selected) show the first window's actual size
            //    and apply typed values only to the group.
            app.UseTheme(Theme.Dark); groupItem.IsSelected = true; Pump(window);
            var widthBox = (TextBox)window.FindName("GroupWidthTextBox");
            var heightBox = (TextBox)window.FindName("GroupHeightTextBox");
            var applySize = (Button)window.FindName("GroupSizeApplyButton");
            Assert.True(widthBox.IsVisible); Assert.Same(group, applySize.Tag);
            var lead = group.Windows[0];
            Assert.Equal(lead.Width.ToString(), widthBox.Text);
            Assert.Equal(lead.Height.ToString(), heightBox.Text);
            Assert.NotEqual("800", widthBox.Text);
            Assert.StartsWith("Actual size: mixed", ((TextBlock)window.FindName("GroupSizeSummaryText")).Text);
            var outsideBefore = native.GetWindowPosition(c.Handle);
            widthBox.Text = "820"; heightBox.Text = "610";
            applySize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(window);
            foreach (var handle in new[] { a.Handle, b.Handle })
            {
                var actual = native.GetWindowPosition(handle);
                Assert.Equal((820, 610), (actual.Width, actual.Height));
            }
            Assert.Equal((outsideBefore.Width, outsideBefore.Height), (native.GetWindowPosition(c.Handle).Width, native.GetWindowPosition(c.Handle).Height));
            Assert.Equal(("820", "610"), (widthBox.Text, heightBox.Text));
            Assert.Equal("Actual size: 820 × 610 px", group.SizeSummary);
            Assert.Contains("2 succeeded", vm.StatusText);
            widthBox.Text = "abc";
            applySize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(820, native.GetWindowPosition(a.Handle).Width);
            Assert.Contains("no windows were changed", vm.StatusText);
            group.SyncSizeInputs(force: true);
            applySize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); // re-applying the shown actual size succeeds
            Assert.Contains("Group resize: 2 succeeded", vm.StatusText);

            // 4) Settings shows each hotkey's registration result; legacy assignments stay as saved.
            tabs.SelectedIndex = SettingsTab; Pump(window);
            var rows = vm.SettingsService.Settings.HotkeySettings;
            Assert.Equal("Ctrl+Alt+Up", rows[0].Keys);
            Assert.All(StatusTexts(window), text => Assert.Equal("Off", text));
            var platform = new ConflictingPlatform((uint)KeyInterop.VirtualKeyFromKey(Key.Up));
            var hotkeys = new HotkeyService(IntPtr.Zero, vm.SettingsService, null, platform);
            typeof(MainWindow).GetField("_hotkeyService", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, hotkeys);
            // Turn one row off through its own checkbox, as a user would; it is pending until applied.
            var topMostToggle = Visuals<CheckBox>((ItemsControl)window.FindName("HotkeySettingsList")).Single(x => ReferenceEquals(x.DataContext, rows[2]));
            topMostToggle.IsChecked = false; topMostToggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent)); Pump(window);
            Assert.False(rows[2].IsEnabled);
            Assert.Equal(HotkeyRegistrationState.Pending, rows[2].RegistrationState);
            hotkeys.ReloadSettings(); Pump(window);
            // The emergency release row is appended to the legacy profile and registers like the others.
            Assert.Equal(new[] { "Conflict", "Registered", "Disabled", "Registered", "Registered", "Registered", "Registered" }, StatusTexts(window));
            Assert.Contains("1409", rows[0].RegistrationDetail);
            Assert.Contains(Visuals<TextBlock>((ItemsControl)window.FindName("HotkeySettingsList")), t => t.Text == rows[0].RegistrationDetail);
            Assert.Equal(new[] { "Ctrl+Alt+Up", "Ctrl+Alt+Down", "Ctrl+Alt+T", "Ctrl+Alt+C", "Ctrl+Alt+Shift+A", "Ctrl+Alt+Shift+Escape", "Ctrl+Alt+Shift+R" },
                new SettingsService(settingsPath).Settings.HotkeySettings.Select(h => h.Keys));

            // 5) No Japanese text remains in any tab, including tooltips.
            for (int tab = 0; tab < tabs.Items.Count; tab++)
            {
                tabs.SelectedIndex = tab; Pump(window);
                foreach (var text in VisibleStrings((DependencyObject)window.Content))
                    Assert.False(HasJapanese(text), $"Tab {((TabItem)tabs.Items[tab]).Header}: '{text}'");
            }

            string? output = Environment.GetEnvironmentVariable("WINDOWSLU_RELIABILITY_RENDER_DIR");
            if (output != null) RenderEvidence(app, window, tabs, groupItem, firstItem, output);
        }
        finally
        {
            window.Close();
            app.Themes.ReadSystemTheme = originalReader;
            app.UseTheme(Theme.Dark);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void RenderEvidence(App app, MainWindow window, TabControl tabs, TreeViewItem groupItem, TreeViewItem firstItem, string output)
    {
        Directory.CreateDirectory(output);
        foreach (var theme in new[] { Theme.Dark, Theme.Light })
        foreach (int width in new[] { 525, 800 })
        {
            app.UseTheme(theme); window.Width = width; window.Height = 700;
            tabs.SelectedIndex = 0; Pump(window);
            firstItem.IsSelected = true; Pump(window);
            // Scroll so the selected window row itself is in view, not only its group header.
            var treeScroll = Visuals<ScrollViewer>((TreeView)window.FindName("WindowTreeView")).First();
            double rowTop = firstItem.TransformToAncestor(treeScroll).Transform(new Point(0, 0)).Y;
            treeScroll.ScrollToVerticalOffset(treeScroll.VerticalOffset + rowTop - 8); Pump(window);
            Capture((FrameworkElement)window.Content, Path.Combine(output, $"{width}x700-Windows-window-selected-{theme}.png"));
            groupItem.IsSelected = true; treeScroll.ScrollToTop(); Pump(window);
            Capture((FrameworkElement)window.Content, Path.Combine(output, $"{width}x700-Windows-group-selected-{theme}.png"));
            tabs.SelectedIndex = SettingsTab; Pump(window);
            var settingsScroll = Visuals<ScrollViewer>((FrameworkElement)window.Content).First(x => x.IsVisible && x.Content is StackPanel);
            settingsScroll.ScrollToTop(); Pump(window);
            Capture((FrameworkElement)window.Content, Path.Combine(output, $"{width}x700-Settings-top-{theme}.png"));
            var list = (ItemsControl)window.FindName("HotkeySettingsList");
            settingsScroll.ScrollToVerticalOffset(settingsScroll.VerticalOffset + list.TransformToAncestor(settingsScroll).Transform(new Point(0, 0)).Y - 60); Pump(window);
            Capture((FrameworkElement)window.Content, Path.Combine(output, $"{width}x700-Settings-hotkeys-{theme}.png"));
            foreach (int tab in new[] { 1, 2, 3, 6 })
            {
                tabs.SelectedIndex = tab; Pump(window);
                Capture((FrameworkElement)window.Content, Path.Combine(output, $"{width}x700-{((TabItem)tabs.SelectedItem).Header}-{theme}.png"));
            }
        }
        window.Width = 525; tabs.SelectedIndex = 0; Pump(window);
    }

    private static string[] StatusTexts(MainWindow window) =>
        Visuals<TextBlock>((ItemsControl)window.FindName("HotkeySettingsList")).Where(t => t.Name == "HotkeyStatusText").Select(t => t.Text).ToArray();

    private static IEnumerable<string> VisibleStrings(DependencyObject root)
    {
        foreach (var element in Visuals<DependencyObject>(root))
        {
            if (element is TextBlock block && !string.IsNullOrEmpty(block.Text)) yield return block.Text;
            if (element is ContentControl { Content: string content }) yield return content;
            if (element is FrameworkElement { ToolTip: string tip }) yield return tip;
        }
    }

    private static bool HasJapanese(string text) =>
        text.Any(ch => ch is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿' or >= 'ｦ' and <= 'ﾟ');

    private static double Contrast(SolidColorBrush foreground, SolidColorBrush background)
    {
        static double L(Color c)
        {
            static double Channel(byte value) { double v = value / 255d; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
            return .2126 * Channel(c.R) + .7152 * Channel(c.G) + .0722 * Channel(c.B);
        }
        double x = L(foreground.Color), y = L(background.Color);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    private static void Capture(FrameworkElement content, string path)
    {
        content.UpdateLayout();
        int width = (int)Math.Ceiling(content.ActualWidth), height = (int)Math.Ceiling(content.ActualHeight);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen()) context.DrawRectangle(new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, width, height) }, null, new Rect(0, 0, width, height));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(drawing);
        using var file = File.Create(path); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Save(file);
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
        public override ObservableCollection<WindowInfo> GetAllWindows() => new(Items); // never enumerate user windows
    }

    private sealed class ConflictingPlatform(uint takenVirtualKey) : IHotkeyPlatform
    {
        private readonly HashSet<int> _active = new();
        private int _error;
        public bool RegisterHotKey(IntPtr windowHandle, int id, uint modifiers, uint virtualKey)
        {
            _error = virtualKey == takenVirtualKey ? 1409 : 0;
            return _error == 0 && _active.Add(id);
        }
        public bool UnregisterHotKey(IntPtr windowHandle, int id) => _active.Remove(id);
        public int GetLastError() => _error;
    }
}
