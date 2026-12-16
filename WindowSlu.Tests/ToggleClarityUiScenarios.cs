using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WindowSlu.Models;
using WindowSlu.Services;
using WindowSlu.ViewModels;

namespace WindowSlu.Tests;

// Row toggles (always on top, click-through, linked drag) must show ON/OFF at a glance and say what they do,
// and turning click-through on must never leave a window that silently ignores the mouse.
// Dedicated hidden HWNDs and a temporary profile only.
internal static class ToggleClarityUiScenarios
{
    public static void Run(App app)
    {
        using var a = new NativeTestWindow(); using var b = new NativeTestWindow();
        string directory = Path.Combine(Path.GetTempPath(), "WindowSlu.Toggles", Guid.NewGuid().ToString("N"));
        var native = new FixtureWindows();
        var window = new MainWindow(directory, false, native) { Title = "WindowSlu isolated toggle verification", Width = 525, Height = 700 };
        try
        {
            var vm = (MainViewModel)window.DataContext;
            var first = new WindowInfo { Handle = a.Handle, Title = "Fixture overlay", ProcessName = "fixture" };
            var second = new WindowInfo { Handle = b.Handle, Title = "Fixture notes", ProcessName = "fixture" };
            foreach (var item in new[] { first, second }) { vm.Windows.Add(item); native.Items.Add(item); }
            var group = vm.GroupingService.CreateManualGroup("Toggle pair", new[] { first, second });
            vm.GroupingService.UpdateGroups(vm.Windows);
            window.Show(); Pump(window);
            app.UseTheme(Theme.Dark); Pump(window);
            var tree = (TreeView)window.FindName("WindowTreeView");
            var groupItem = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromItem(group)!;
            groupItem.IsExpanded = true; Pump(window);
            var firstItem = (TreeViewItem)groupItem.ItemContainerGenerator.ContainerFromItem(first)!;
            var pin = Named<ToggleButton>(firstItem, "RowPinToggle");
            var through = Named<ToggleButton>(firstItem, "RowClickThroughToggle");
            var link = Named<ToggleButton>(firstItem, "RowLinkedDragToggle");
            var badge = Named<Border>(firstItem, "RowClickThroughBadge");
            var bar = (Border)window.FindName("ClickThroughWarningBar");

            // 1) Single-colour glyphs (colour emoji ignore Foreground), OFF = outline, and the state is in name and tooltip.
            foreach (var toggle in new[] { pin, through, link })
            {
                Assert.Equal("Segoe MDL2 Assets", toggle.FontFamily.Source);
                Assert.Equal(Colors.Transparent, ((SolidColorBrush)toggle.Background).Color);
                Assert.Contains("(off)", AutomationProperties.GetName(toggle));
                Assert.Contains("OFF", toggle.ToolTip?.ToString() ?? "", StringComparison.Ordinal);
            }
            Assert.Contains("cannot click this window", through.ToolTip!.ToString());
            Assert.Contains("Ctrl+Alt+Shift+Esc", through.ToolTip!.ToString());
            Assert.False(badge.IsVisible); Assert.False(bar.IsVisible);

            // Hover must not look like ON: in the shared style the IsChecked trigger comes after IsMouseOver, so ON wins.
            var shared = (Style)window.FindResource("IconToggleButtonStyle");
            var triggers = shared.Triggers.OfType<Trigger>().ToList();
            Assert.True(triggers.FindIndex(t => t.Property == ToggleButton.IsCheckedProperty) > triggers.FindIndex(t => t.Property == UIElement.IsMouseOverProperty));
            Assert.DoesNotContain(triggers.Single(t => t.Property == UIElement.IsMouseOverProperty).Setters.OfType<Setter>(), s => s.Property == Control.BackgroundProperty);

            // 2) Always on top: filled when ON, reported, and back to an outline when OFF.
            Click(pin); vm.CommitReport();
            Assert.Equal(native.IsTopMost(a.Handle), first.IsTopMost);
            if (first.IsTopMost) // the desktop may refuse the Z order; the result is then reported as a failure
            {
                Assert.True(pin.IsChecked);
                Assert.Same(window.FindResource("ToggleOnBackground"), pin.Background);
                Assert.Contains("(on)", AutomationProperties.GetName(pin));
                Assert.StartsWith("Always on top ON: 'Fixture overlay'", vm.History.Latest!.Message);
                Click(pin); vm.CommitReport();
                Assert.False(first.IsTopMost); Assert.False(pin.IsChecked);
                Assert.StartsWith("Always on top OFF", vm.History.Latest!.Message);
            }
            else Assert.True(vm.History.Latest!.IsFailure);

            // 3) Click-through ON: warning colour, row label, warning bar with the count, and an Undo that works.
            Click(through); vm.CommitReport();
            Assert.True(native.IsClickThrough(a.Handle)); Assert.True(first.IsClickThrough);
            Assert.True(through.IsChecked);
            Assert.Same(window.FindResource("WarningBackground"), through.Background);
            Assert.Contains("(on)", AutomationProperties.GetName(through));
            Assert.True(badge.IsVisible); Assert.True(bar.IsVisible);
            Assert.Equal(1, vm.ClickThroughCount);
            Assert.Contains("'Fixture overlay'", ((TextBlock)window.FindName("ClickThroughWarningText")).Text);
            var record = vm.History.Latest!;
            Assert.StartsWith("Click-through ON: 'Fixture overlay' now ignores mouse clicks", record.Message);
            Assert.True(record.CanUndo); Assert.False(record.IsFailure);
            Assert.Equal(OperationHistory.LongToast, OperationHistory.ToastDuration(record));
            Assert.True(record.RunUndo()); vm.CommitReport(); Pump(window);
            Assert.False(native.IsClickThrough(a.Handle)); Assert.False(first.IsClickThrough);
            Assert.False(through.IsChecked); Assert.False(badge.IsVisible); Assert.False(bar.IsVisible);
            Assert.StartsWith("Click-through OFF", vm.History.Latest!.Message);

            // 4) A window made click-through elsewhere (hotkey, another tool) shows up in the bar after a refresh;
            //    "Make all clickable" releases every listed window and the bar disappears.
            Assert.True(native.SetClickThrough(a.Handle, true)); Assert.True(native.SetClickThrough(b.Handle, true));
            Wait(vm.RefreshWindowList(), window);
            Assert.Equal(2, vm.ClickThroughCount); Assert.True(bar.IsVisible);
            Assert.StartsWith("⚠ 2 windows ignore mouse clicks", ((TextBlock)window.FindName("ClickThroughWarningText")).Text);
            ((Button)window.FindName("ReleaseAllClickThroughButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); vm.CommitReport(); Pump(window);
            Assert.False(native.IsClickThrough(a.Handle)); Assert.False(native.IsClickThrough(b.Handle));
            Assert.Equal(0, vm.ClickThroughCount); Assert.False(bar.IsVisible);
            Assert.Equal("Release click-through: 2 succeeded, 0 failed, 0 unmatched, 0 ambiguous", vm.History.Latest!.Message);

            // 5) A refused change is a failure, and the icon keeps showing the actual (unchanged) state.
            native.RejectHandle = a.Handle;
            Click(through); vm.CommitReport();
            Assert.False(first.IsClickThrough); Assert.False(through.IsChecked);
            Assert.True(vm.History.Latest!.IsFailure);
            Assert.StartsWith("Could not turn click-through on for 'Fixture overlay'", vm.History.Latest.Message);
            native.RejectHandle = IntPtr.Zero;

            // 6) The inspector offers the same switches with words, sharing the handlers.
            firstItem.IsSelected = true; Pump(window);
            var inspectorThrough = (CheckBox)window.FindName("InspectorClickThroughCheck");
            Assert.True(inspectorThrough.IsVisible); Assert.False(inspectorThrough.IsChecked);
            Click(inspectorThrough); vm.CommitReport();
            Assert.True(first.IsClickThrough); Assert.True(inspectorThrough.IsChecked); Assert.True(through.IsChecked);
            Click(inspectorThrough); vm.CommitReport();
            Assert.False(first.IsClickThrough); Assert.False(inspectorThrough.IsChecked);
            Assert.True(BindingOperations.IsDataBound(inspectorThrough, ToggleButton.IsCheckedProperty)); // the click did not break the binding
            Assert.True(BindingOperations.IsDataBound(through, ToggleButton.IsCheckedProperty));

            // 7) Opacity cannot go below 10%: row slider, inspector editor and the decrease hotkey.
            var rowSlider = Named<Slider>(firstItem, "RowOpacitySlider");
            Assert.Equal(WindowService.MinOpacityPercent, rowSlider.Minimum);
            var opacityEditor = Visuals<WindowSlu.Controls.IntegerEditor>((DependencyObject)window.FindName("WindowInspectorPanel")).Single(x => Equals(x.Tag, "Opacity"));
            Assert.Equal(WindowService.MinOpacityPercent, opacityEditor.Minimum);
            ((TextBox)opacityEditor.FindName("NumberBox")).Text = "0";
            ((Button)opacityEditor.FindName("SetButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump(window);
            Assert.Equal(100, native.GetTransparency(a.Handle)); // refused by the editor, nothing applied
            Assert.True(((TextBlock)opacityEditor.FindName("ErrorCaption")).IsVisible);
            Assert.True(rowSlider.Focus());
            for (int i = 0; i < 12; i++) Slider.DecreaseLarge.Execute(null, rowSlider);
            Pump(window);
            Assert.InRange(native.GetTransparency(a.Handle), WindowService.MinOpacityPercent - 1, WindowService.MinOpacityPercent + 1);

            // 8) Both themes: ON glyph/background and the warning text keep a readable contrast.
            foreach (var theme in new[] { Theme.Dark, Theme.Light })
            {
                app.UseTheme(theme); Pump(window);
                Brush(app, "ToggleOnForeground", "ToggleOnBackground", 4.5, theme);
                Brush(app, "WarningForeground", "WarningBackground", 4.5, theme);
                Brush(app, "WarningText", "ListBackgroundColor", 4.5, theme);
                Brush(app, "WarningText", "SelectedItemBackground", 4.5, theme);
                Brush(app, "MutedForegroundColor", "ListBackgroundColor", 4.5, theme);
                Brush(app, "ToggleOffBorder", "ListBackgroundColor", 3.0, theme);
            }
            app.UseTheme(Theme.Dark); Pump(window);

            string? output = Environment.GetEnvironmentVariable("WINDOWSLU_RELIABILITY_RENDER_DIR");
            if (output != null)
            {
                Assert.True(native.SetClickThrough(b.Handle, true)); second.IsClickThrough = true;
                native.SetTopMost(a.Handle, true); first.IsTopMost = native.IsTopMost(a.Handle);
                foreach (var theme in new[] { Theme.Dark, Theme.Light })
                foreach (int size in new[] { 525, 800 })
                {
                    app.UseTheme(theme); window.Width = size; window.Height = 700; Pump(window);
                    RenderEvidence(window, output, $"{size}x700-Windows-toggles-{theme}");
                }
                app.UseTheme(Theme.Dark); window.Width = 525;
                native.SetClickThrough(b.Handle, false); native.SetTopMost(a.Handle, false);
            }
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void Brush(App app, string foreground, string background, double minimum, Theme theme)
    {
        double ratio = Contrast((SolidColorBrush)app.FindResource(foreground), (SolidColorBrush)app.FindResource(background));
        Assert.True(ratio >= minimum, $"{theme}: {foreground} on {background} contrast {ratio:0.00} < {minimum}");
    }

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

    /// <summary>A user click: the toggle flips itself, then the Click handler runs (as ButtonBase does).</summary>
    private static void Click(ToggleButton toggle)
    {
        toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, toggle.IsChecked != true);
        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump(Window.GetWindow(toggle)!);
    }

    private static T Named<T>(DependencyObject root, string name) where T : FrameworkElement => Visuals<T>(root).First(x => x.Name == name);

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T item) yield return item;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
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

    private sealed class FixtureWindows : WindowService
    {
        public ObservableCollection<WindowInfo> Items { get; } = new();
        public IntPtr RejectHandle { get; set; }
        public override ObservableCollection<WindowInfo> GetAllWindows() => new(Items); // never enumerate user windows
        public override bool SetClickThrough(IntPtr handle, bool enabled) => handle != RejectHandle && base.SetClickThrough(handle, enabled);
    }
}
