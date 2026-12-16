using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media;
using WindowSlu.Models;
using WindowSlu.Controls;
using WindowSlu.Services;
using WindowSlu.ViewModels;
using Button = System.Windows.Controls.Button;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace WindowSlu
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        // One source of truth for the operation target: the view model's selection (also what the inspector shows).
        private WindowInfo? _selectedWindowInfo { get => _viewModel.SelectedWindow; set => _viewModel.SelectedWindow = value; }
        private readonly ThemeService _themeService;
        private readonly SettingsService _settingsService;
        private HotkeyService? _hotkeyService;
        private GlobalMouseHookService? _globalMouseHookService;
        private bool _syncingThemeControls;
        private IntPtr _hwnd;

        private Hardcodet.Wpf.TaskbarNotification.TaskbarIcon? MyNotifyIcon;
        private ContextMenu? _contextMenu;
        private MenuItem? _showMenuItem;
        private MenuItem? _exitMenuItem;
        private readonly MainViewModel _viewModel;
        private DispatcherTimer? _indicatorTimer;

        private readonly bool _enableSystemHooks;
        public MainWindow() : this(null, true) { }

        public MainWindow(string? dataDirectory, bool enableSystemHooks, WindowService? windowServiceOverride = null, IDisplayPlatform? displayPlatformOverride = null)
        {
            _enableSystemHooks = enableSystemHooks;
            LoggingService.LogInfo("MainWindow constructor called.");
            InitializeComponent();
            InitializeIndicatorTimer();

            var windowService = windowServiceOverride ?? new WindowService();
            _themeService = (Application.Current as App)?.Themes ?? new ThemeService();
            _settingsService = new SettingsService(dataDirectory == null ? null : System.IO.Path.Combine(dataDirectory, "settings.json"));
            _viewModel = new MainViewModel(_settingsService, windowService, this, dataDirectory, enableSystemHooks, displayPlatformOverride);
            _viewModel.Display.PresetEdited += (s, e) => SaveDisplayPresets(_viewModel.Display.SelectedPreset);
            // Windows, another tool or a remote client can change the displays: keep the Display tab current.
            if (enableSystemHooks) Microsoft.Win32.SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
            this.DataContext = _viewModel;

            // Tests can render the UI without installing system input hooks.
            if (enableSystemHooks)
            try
            {
                _globalMouseHookService = new GlobalMouseHookService();
                _globalMouseHookService.GlobalMouseWheelEvent += (sender, e) =>
                {
                    try
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            if (e.WindowHandle == IntPtr.Zero)
                            {
                                return;
                            }

                            // メインウィンドウ自体は対象外
                            if (e.WindowHandle == _hwnd)
                            {
                                return;
                            }

                            // 管理対象のウィンドウか確認
                            var windowInfo = _viewModel.Windows.FirstOrDefault(w => w.Handle == e.WindowHandle);
                            if (windowInfo == null)
                            {
                                return;
                            }

                            if (!_settingsService.Settings.MouseWheelOpacityEnabled) return;
                            int currentOpacity = _viewModel.WindowService.GetTransparency(e.WindowHandle);

                            const int step = 10;
                            int direction = e.Delta > 0 ? 1 : -1;
                            int newOpacity = Math.Max(WindowService.MinOpacityPercent, Math.Min(100, currentOpacity + direction * step));

                            if (newOpacity == currentOpacity)
                            {
                                e.Handled = true;
                                return;
                            }

                            if (!SetTransparency(e.WindowHandle, newOpacity)) return;
                            ShowTransparencyIndicator(windowInfo.Opacity);
                            _viewModel.StatusText = $"Opacity: {windowInfo.Opacity}% (Ctrl+MouseWheel)";

                            // 他アプリのズームなど既定動作を抑制
                            e.Handled = true;
                        });
                    }
                    catch (Exception ex)
                    {
                        LoggingService.LogError($"Error handling global mouse wheel event: {ex.Message}");
                    }
                };
                LoggingService.LogInfo("GlobalMouseHookService initialized successfully.");
            }
            catch (Exception ex)
            {
                LoggingService.LogError($"Failed to initialize GlobalMouseHookService: {ex.Message}");
            }

            // The saved mode is the only theme source; System alone follows later Windows changes.
            _themeService.ThemeChanged += ThemeService_ThemeChanged;
            _themeService.SetMode(ThemeService.ParseMode(_settingsService.Settings.Theme));
            // Each Settings row shows its registration result; until hotkeys are applied nothing is registered.
            HotkeyService.MarkGloballyOff(_settingsService.Settings.HotkeySettings);

            // Start with Windows lives in HKCU\...\Run; an isolated host (tests) uses memory and never touches the registry.
            Startup = new StartupRegistration(enableSystemHooks ? new RegistryStartupStore() : new MemoryStartupStore(), Environment.ProcessPath);
            RefreshStartupControls();
            AboutVersionText.Text = $"Version {VersionText}";
            AboutPathText.Text = $"Running from {Environment.ProcessPath ?? "an unknown location"}";
            if (enableSystemHooks && _settingsService.Settings.StartMinimized) WindowState = WindowState.Minimized; // hidden to the tray once loaded
            if (Application.Current != null) Application.Current.SessionEnding += App_SessionEnding;

            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
            Closed += MainWindow_Closed;
        }

        public StartupRegistration Startup { get; }

        /// <summary>"2.5.0 (commit 1a2b3c4)": the version and the commit it was built from, to tell which copy a shortcut opens.</summary>
        public static string VersionText
        {
            get
            {
                var assembly = typeof(MainWindow).Assembly;
                string informational = System.Reflection.CustomAttributeExtensions
                    .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(assembly)?.InformationalVersion
                    ?? assembly.GetName().Version?.ToString() ?? "unknown";
                int plus = informational.IndexOf('+');
                if (plus < 0) return informational;
                string commit = informational[(plus + 1)..];
                return $"{informational[..plus]} (commit {(commit.Length > 7 ? commit[..7] : commit)})";
            }
        }
        /// <summary>True once WindowSlu is really exiting (tray Exit, Windows sign-out): closing no longer hides to the tray.</summary>
        private bool _exiting;
        private bool _trayHintShown;
        private void App_SessionEnding(object? sender, SessionEndingCancelEventArgs e) => _exiting = true;

        /// <summary>The close button hides to the tray only when asked to, while not exiting, and when a tray icon exists to come back.</summary>
        public static bool ShouldHideOnClose(bool closeToTray, bool exiting, bool trayAvailable) => closeToTray && !exiting && trayAvailable;

        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            if (!ShouldHideOnClose(_settingsService.Settings.CloseToTray, _exiting || Dispatcher.HasShutdownStarted, MyNotifyIcon != null)) return;
            e.Cancel = true;
            Hide();
            if (_trayHintShown || MyNotifyIcon == null) return;
            _trayHintShown = true;
            MyNotifyIcon.ShowBalloonTip("WindowSlu is still running", "The close button hides WindowSlu to the tray. Use Exit in the tray menu to quit.",
                Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);
        }

        private void InitializeIndicatorTimer()
        {
            _indicatorTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _indicatorTimer.Tick += (s, e) =>
            {
                if(TransparencyIndicator != null)
                {
                    TransparencyIndicator.Visibility = Visibility.Collapsed;
                }
                _indicatorTimer.Stop();
            };
        }

        public void ShowTransparencyIndicator(int newOpacity)
        {
            if (TransparencyIndicator != null && TransparencyValueText != null)
            {
                TransparencyValueText.Text = $"{newOpacity}%";
                TransparencyIndicator.Visibility = Visibility.Visible;
                _indicatorTimer?.Stop();
                _indicatorTimer?.Start();
            }
        }

        private void HandleHotkey(HotkeySetting setting)
        {
            var action = setting.Action;
            var parameter = setting.Parameter;

            // プリセット適用アクションは別処理
            if (action == HotkeyAction.ApplyPreset)
            {
                HandleApplyPresetHotkey(setting.PresetId);
                return;
            }
            // Emergency release works whatever window is in front, including when WindowSlu itself is hidden.
            if (action == HotkeyAction.ReleaseAllClickThrough)
            {
                ReleaseAllClickThrough();
                return;
            }
            // Display settings do not depend on the foreground window either.
            if (action == HotkeyAction.ApplyDisplayPreset)
            {
                var displayPreset = setting.PresetId == null ? null : _viewModel.Display.Store.GetById(setting.PresetId);
                if (displayPreset == null) _viewModel.StatusText = "Display preset not found";
                else ApplyDisplayPreset(displayPreset);
                return;
            }
            if (action == HotkeyAction.RestoreDisplaySettings)
            {
                RestoreDisplaySettings();
                return;
            }

            IntPtr foregroundWindow = WindowService.GetForegroundWindow();
            if (foregroundWindow == IntPtr.Zero)
            {
                LoggingService.LogInfo("No foreground window found.");
                return;
            }

            if (foregroundWindow == _hwnd)
            {
                LoggingService.LogInfo("Skipping hotkey action on main application window to prevent unintended side effects.");
                return;
            }

            LoggingService.LogInfo($"Operating on foreground window: {foregroundWindow}");

            switch (action)
            {
                case HotkeyAction.IncreaseOpacity:
                    {
                        int currentOpacity = _viewModel.WindowService.GetTransparency(foregroundWindow);
                        int newOpacity = Math.Min(100, currentOpacity + parameter);
                        SetTransparency(foregroundWindow, newOpacity);
                        ShowTransparencyIndicator(newOpacity);
                        break;
                    }
                case HotkeyAction.DecreaseOpacity:
                    {
                        int currentOpacity = _viewModel.WindowService.GetTransparency(foregroundWindow);
                        int newOpacity = Math.Max(WindowService.MinOpacityPercent, currentOpacity - parameter);
                        SetTransparency(foregroundWindow, newOpacity);
                        ShowTransparencyIndicator(_viewModel.WindowService.GetTransparency(foregroundWindow));
                        break;
                    }
                case HotkeyAction.SetOpacity:
                    {
                        SetTransparency(foregroundWindow, parameter);
                        ShowTransparencyIndicator(_viewModel.WindowService.GetTransparency(foregroundWindow));
                        break;
                    }
                case HotkeyAction.ToggleTopMost:
                    SetTopMostAndReport(foregroundWindow, !_viewModel.WindowService.IsTopMost(foregroundWindow));
                    break;
                case HotkeyAction.ToggleClickThrough:
                    SetClickThroughAndReport(foregroundWindow, !_viewModel.WindowService.IsClickThrough(foregroundWindow));
                    break;
                case HotkeyAction.SetAllTo80:
                    SetAllWindowsOpacity(80);
                    break;
            }
        }

        /// <summary>
        /// すべてのプリセットのホットキーを登録
        /// </summary>
        private void RegisterAllPresetHotkeys()
        {
            if (_hotkeyService == null) return;
            var errors = _hotkeyService.LastRegistrationErrors.ToList();
            foreach (var preset in _viewModel.PresetService.Presets)
                if (!string.IsNullOrWhiteSpace(preset.HotKey) && !_hotkeyService.RegisterPresetHotkey(preset.Id, preset.HotKey))
                    errors.AddRange(_hotkeyService.LastRegistrationErrors);
            foreach (var preset in _viewModel.Display.Store.Presets)
                if (!string.IsNullOrWhiteSpace(preset.HotKey) && !_hotkeyService.RegisterPresetHotkey(preset.Id, preset.HotKey, HotkeyAction.ApplyDisplayPreset))
                    errors.AddRange(_hotkeyService.LastRegistrationErrors);
            _viewModel.StatusText = errors.Count == 0 ? "Hotkeys enabled" : string.Join("; ", errors);
        }

        /// <summary>
        /// プリセット適用ホットキーの処理
        /// </summary>
        private void HandleApplyPresetHotkey(string? presetId)
        {
            var preset = presetId == null ? null : _viewModel.PresetService.GetPresetById(presetId);
            if (preset == null) { _viewModel.StatusText = "Preset not found"; return; }
            ShowOperationResult($"Preset '{preset.Name}'", _viewModel.PresetService.ApplyPreset(preset, _viewModel.WindowGroups));
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            LoggingService.LogInfo("MainWindow_Loaded event triggered.");
            // An isolated host supplies its own windows. Never enumerate user apps or create tray hooks.
            if (!_enableSystemHooks) { _hwnd = new WindowInteropHelper(this).EnsureHandle(); return; }

            // Restore window position and size with validation
            RestoreWindowPosition();

            _hwnd = new WindowInteropHelper(this).EnsureHandle();
            if (_enableSystemHooks && _settingsService.Settings.HotkeysEnabled)
            {
                _hotkeyService = new HotkeyService(_hwnd, _settingsService, HandleHotkey);

                // 既存プリセットのホットキーを登録
                RegisterAllPresetHotkeys();
            }

            // Add a hook to receive window messages
            if (PresentationSource.FromVisual(this) is HwndSource source)
            {
                source.AddHook(WndProc);
            }

            try
            {
                MyNotifyIcon = (Hardcodet.Wpf.TaskbarNotification.TaskbarIcon)FindResource("NotifyIcon");
                if (MyNotifyIcon != null)
                {
                    _contextMenu = new ContextMenu();

                    // Show
                    _showMenuItem = new MenuItem { Header = "Show WindowSlu" };
                    _showMenuItem.Click += ShowMenuItem_Click;
                    _contextMenu.Items.Add(_showMenuItem);

                    _contextMenu.Items.Add(new Separator());

                    // Emergency: reachable even when a click-through window covers WindowSlu.
                    var releaseItem = new MenuItem { Header = "Release all click-through" };
                    releaseItem.Click += (s, e) => ReleaseAllClickThrough();
                    _contextMenu.Items.Add(releaseItem);
                    var resetItem = new MenuItem { Header = "Reset all to 100%" };
                    resetItem.Click += (s, e) => SetAllWindowsOpacity(100);
                    _contextMenu.Items.Add(resetItem);

                    // Quick Opacity
                    var opacityMenu = new MenuItem { Header = "Set All Opacity" };
                    var opacity100 = new MenuItem { Header = "100% (Opaque)" };
                    opacity100.Click += (s, e) => SetAllWindowsOpacity(100);
                    var opacity80 = new MenuItem { Header = "80%" };
                    opacity80.Click += (s, e) => SetAllWindowsOpacity(80);
                    var opacity50 = new MenuItem { Header = "50%" };
                    opacity50.Click += (s, e) => SetAllWindowsOpacity(50);
                    opacityMenu.Items.Add(opacity100);
                    opacityMenu.Items.Add(opacity80);
                    opacityMenu.Items.Add(opacity50);
                    _contextMenu.Items.Add(opacityMenu);

                    // Presets submenu (dynamically populated)
                    var presetsMenu = new MenuItem { Header = "Apply Preset" };
                    presetsMenu.SubmenuOpened += (s, e) => RefreshPresetsSubmenu(presetsMenu);
                    _contextMenu.Items.Add(presetsMenu);

                    // Layouts submenu (dynamically populated)
                    var layoutsMenu = new MenuItem { Header = "Restore Layout" };
                    layoutsMenu.SubmenuOpened += (s, e) => RefreshLayoutsSubmenu(layoutsMenu);
                    _contextMenu.Items.Add(layoutsMenu);

                    // Display presets: switch resolution, scale and HDR without opening the window (for example, before streaming).
                    _contextMenu.Items.Add(new Separator());
                    var displayMenu = new MenuItem { Header = "Display presets" };
                    displayMenu.Items.Add(new MenuItem { Header = "(No display presets)", IsEnabled = false });
                    displayMenu.SubmenuOpened += (s, e) => RefreshDisplayPresetsSubmenu(displayMenu);
                    _contextMenu.Items.Add(displayMenu);
                    var restoreDisplayItem = new MenuItem { Header = "Restore previous display settings" };
                    restoreDisplayItem.Click += (s, e) => RestoreDisplaySettings();
                    _contextMenu.Items.Add(restoreDisplayItem);

                    _contextMenu.Items.Add(new Separator());

                    // Exit
                    _exitMenuItem = new MenuItem { Header = "Exit" };
                    _exitMenuItem.Click += ExitMenuItem_Click;
                    _contextMenu.Items.Add(_exitMenuItem);

                    MyNotifyIcon.ContextMenu = _contextMenu;
                    // A resident tool: the tray icon (and its emergency items) stays available while the window is open.
                    MyNotifyIcon.Visibility = Visibility.Visible;
                    if (_settingsService.Settings.StartMinimized) { Hide(); WindowState = WindowState.Normal; }
                }
            }
            catch (ResourceReferenceKeyNotFoundException ex)
            {
                System.Diagnostics.Debug.WriteLine($"[DEBUG] Failed to load NotifyIcon from resources. It might be created later. Details: {ex.Message}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[DEBUG] An unexpected error occurred with NotifyIcon: {ex.Message}");
            }

            await _viewModel.RefreshWindowList();
            _viewModel.InitializeGroups();
            _viewModel.Start();
            var loadErrors = new[] { _settingsService.LastError, _viewModel.PresetService.LastError, _viewModel.LayoutService.LastError }.Where(error => error != null);
            if (loadErrors.Any()) _viewModel.StatusText = string.Join("; ", loadErrors);
        }

        private void MainWindow_Closed(object? sender, EventArgs e)
        {
            LoggingService.LogInfo("Main window closing. Disposing resources.");
            _hotkeyService?.Dispose();
            _globalMouseHookService?.Dispose();

            // Save window position and size
            if (double.IsFinite(this.Left)) _settingsService.Settings.WindowLeft = this.Left;
            if (double.IsFinite(this.Top)) _settingsService.Settings.WindowTop = this.Top;
            if (double.IsFinite(this.Width)) _settingsService.Settings.WindowWidth = this.Width;
            if (double.IsFinite(this.Height)) _settingsService.Settings.WindowHeight = this.Height;

            _themeService.ThemeChanged -= ThemeService_ThemeChanged;
            if (Application.Current != null) Application.Current.SessionEnding -= App_SessionEnding;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
            // An unanswered prompt means Revert, also when WindowSlu exits before the countdown ends.
            PendingDisplayConfirmation?.Revert();

            if (_viewModel.PresetService.LastError == null && !_viewModel.PresetService.SavePresets())
                MessageBox.Show(_viewModel.PresetService.LastError, "Groups save failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (!_settingsService.SaveSettings()) MessageBox.Show(_settingsService.LastError, "Settings save failed", MessageBoxButton.OK, MessageBoxImage.Warning);

            _viewModel.Stop();
            MyNotifyIcon?.Dispose();
        }

        private bool SetTransparency(IntPtr hWnd, int percent)
        {
            bool wasReading = _readingWindowState;
            _readingWindowState = true;
            try
            {
                bool success = _viewModel.WindowService.SetTransparency(hWnd, percent);
                var window = _viewModel.Windows.FirstOrDefault(w => w.Handle == hWnd);
                if (window != null) window.Opacity = _viewModel.WindowService.GetTransparency(hWnd);
                if (!success) _viewModel.StatusText = "Could not change opacity; the actual value has been reloaded.";
                return success;
            }
            finally { _readingWindowState = wasReading; }
        }


        /// <summary>
        /// ウィンドウ位置を復元し、画面外の場合は中央に配置する
        /// </summary>
        private void RestoreWindowPosition()
        {
            double left = _settingsService.Settings.WindowLeft;
            double top = _settingsService.Settings.WindowTop;
            double width = _settingsService.Settings.WindowWidth;
            double height = _settingsService.Settings.WindowHeight;

            // サイズの検証（最小サイズを確保）
            if (width < 400) width = 800;
            if (height < 300) height = 450;

            // 画面の作業領域を取得
            var workArea = SystemParameters.WorkArea;

            // 位置の検証（画面内に収まるか確認）
            bool isPositionValid =
                left >= workArea.Left - 100 &&
                left < workArea.Right - 100 &&
                top >= workArea.Top - 50 &&
                top < workArea.Bottom - 100;

            if (!isPositionValid)
            {
                // 画面外の場合は中央に配置
                left = (workArea.Width - width) / 2 + workArea.Left;
                top = (workArea.Height - height) / 2 + workArea.Top;
                LoggingService.LogInfo($"Window position was off-screen. Resetting to center: ({left}, {top})");
            }

            this.Left = left;
            this.Top = top;
            this.Width = width;
            this.Height = height;

            LoggingService.LogInfo($"Window position restored: Left={left}, Top={top}, Width={width}, Height={height}");
        }

        // --- Event Handlers ---
        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }
        private void MinimizeButton_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }
        private void MaximizeButton_Click(object sender, RoutedEventArgs e) { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }
        private void CloseButton_Click(object sender, RoutedEventArgs e) { Close(); }
        private void WindowListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Losing the list selection (the tree took over, or the results were refreshed) keeps the current target.
            if ((sender as ListView)?.SelectedItem is not WindowInfo info) return;
            _selectedWindowInfo = info;
            _viewModel.SelectedWindow = info;
            ClearTreeSelection(WindowTreeView);
            _viewModel.SelectedGroup = null;
            RevealWindowControls(info);
        }

        // --- Search (quick jump) ---
        private void WindowFilterTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                var target = AllWindowsListView.SelectedItem as WindowInfo ?? _viewModel.FilteredWindows.Cast<WindowInfo>().FirstOrDefault();
                if (target == null || !SelectWindowInTree(target, focus: true))
                    _viewModel.StatusText = _viewModel.IsSearching ? "No matching window to select." : "Type part of a window title or process name first.";
                e.Handled = true;
            }
            else if (e.Key == Key.Down && _viewModel.IsSearching && AllWindowsListView.Items.Count > 0)
            {
                if (AllWindowsListView.SelectedIndex < 0) AllWindowsListView.SelectedIndex = 0;
                AllWindowsListView.UpdateLayout();
                (AllWindowsListView.ItemContainerGenerator.ContainerFromIndex(AllWindowsListView.SelectedIndex) as ListViewItem)?.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && WindowFilterTextBox.Text.Length > 0)
            {
                WindowFilterTextBox.Clear();
                e.Handled = true;
            }
        }

        private void AllWindowsListView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && AllWindowsListView.SelectedItem is WindowInfo info) { SelectWindowInTree(info, focus: true); e.Handled = true; }
            else if (e.Key == Key.Up && AllWindowsListView.SelectedIndex <= 0) { WindowFilterTextBox.Focus(); e.Handled = true; }
        }

        private void AllWindowsListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (AllWindowsListView.SelectedItem is WindowInfo info) SelectWindowInTree(info, focus: true);
        }

        /// <summary>Selects the window's row in the tree (expanding its group), so the inspector shows it.</summary>
        internal bool SelectWindowInTree(WindowInfo info, bool focus)
        {
            var group = _viewModel.WindowGroups.FirstOrDefault(g => g.Windows.Any(w => w.Handle == info.Handle));
            if (group == null) return false;
            var item = group.Windows.First(w => w.Handle == info.Handle);
            group.IsExpanded = true;
            WindowTreeView.UpdateLayout();
            if (WindowTreeView.ItemContainerGenerator.ContainerFromItem(group) is not TreeViewItem parent) return false;
            parent.IsExpanded = true; parent.UpdateLayout();
            if (parent.ItemContainerGenerator.ContainerFromItem(item) is not TreeViewItem row) return false;
            row.IsSelected = true;
            row.BringIntoView();
            if (focus) row.Focus();
            return true;
        }

        // --- Inspector placement ---
        /// <summary>From this width of the Windows tab body the inspector sits to the right of the tree instead of below it.</summary>
        public const double SideInspectorMinWidth = 760;
        public const double SideInspectorWidth = 370;
        /// <summary>Default inspector height below the tree; the splitter changes it and the last height is kept.</summary>
        public const double BottomInspectorHeight = 180;
        private double _bottomInspectorHeight = BottomInspectorHeight;
        public bool IsInspectorBeside => Grid.GetColumn(InspectorPanel) == 1;

        private void WindowsBody_SizeChanged(object sender, SizeChangedEventArgs e) => PlaceInspector(e.NewSize.Width);

        private void PlaceInspector(double width)
        {
            bool beside = width >= SideInspectorMinWidth;
            if (beside == IsInspectorBeside && InspectorColumn.Width.Value == (beside ? SideInspectorWidth : 0)) return;
            if (beside && InspectorRow.ActualHeight > 0) _bottomInspectorHeight = InspectorRow.ActualHeight;
            Grid.SetRow(InspectorPanel, beside ? 0 : 2);
            Grid.SetRowSpan(InspectorPanel, beside ? 3 : 1);
            Grid.SetColumn(InspectorPanel, beside ? 1 : 0);
            InspectorColumn.Width = new GridLength(beside ? SideInspectorWidth : 0);
            InspectorSplitter.Visibility = beside ? Visibility.Collapsed : Visibility.Visible;
            InspectorRow.MinHeight = beside ? 0 : 80;
            InspectorRow.Height = new GridLength(beside ? 0 : _bottomInspectorHeight);
            InspectorPanel.Margin = beside ? new Thickness(0, 0, 10, 0) : new Thickness(10, 4, 10, 0);
            InspectorPanel.Padding = beside ? new Thickness(10, 0, 0, 0) : new Thickness(0, 4, 0, 0);
            InspectorPanel.SetResourceReference(Border.BorderBrushProperty, "BorderColor");
            InspectorPanel.BorderThickness = beside ? new Thickness(1, 0, 0, 0) : new Thickness(0);
        }

        // --- Toast and operation history ---
        private void HistoryToggle_Click(object sender, RoutedEventArgs e) => _viewModel.History.IsPanelOpen = !_viewModel.History.IsPanelOpen;
        private void ToastClose_Click(object sender, RoutedEventArgs e) => _viewModel.History.DismissToast();
        private void ToastDetails_Click(object sender, RoutedEventArgs e) => _viewModel.History.IsPanelOpen = true;
        private void ToastUndo_Click(object sender, RoutedEventArgs e)
        {
            var record = _viewModel.History.Toast;
            _viewModel.History.DismissToast();
            record?.RunUndo();
        }
        private void HistoryUndo_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: OperationRecord record }) record.RunUndo();
        }

        private void WindowTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (e.NewValue != null) AllWindowsListView.SelectedItem = null;
            if (e.NewValue is WindowInfo windowInfo)
            {
                _selectedWindowInfo = windowInfo;
                _viewModel.SelectedWindow = windowInfo;
                _viewModel.SelectedGroup = null;
            }
            else if (e.NewValue is WindowGroup group)
            {
                _selectedWindowInfo = null;
                _viewModel.SelectedWindow = null;
                _viewModel.SelectedGroup = group;
                GroupNameTextBox.Text = group.Name;
            }
        }

        // Reveal without selecting/focusing: retain search text, list selection and keyboard focus.
        private void RevealWindowControls(WindowInfo info)
        {
            var group = _viewModel.WindowGroups.FirstOrDefault(g => g.Windows.Any(w => w.Handle == info.Handle));
            if (group == null) return;
            group.IsExpanded = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (_viewModel.SelectedWindow?.Handle != info.Handle) return;
                WindowTreeView.UpdateLayout();
                if (WindowTreeView.ItemContainerGenerator.ContainerFromItem(group) is TreeViewItem parent)
                {
                    parent.IsExpanded = true; parent.UpdateLayout();
                    if (parent.ItemContainerGenerator.ContainerFromItem(info) is TreeViewItem row) row.BringIntoView(new Rect(0, 0, row.ActualWidth, Math.Min(row.ActualHeight, 100)));
                }
            }));
        }

        private static void ClearTreeSelection(ItemsControl parent)
        {
            foreach (var item in parent.Items)
                if (parent.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem container)
                {
                    if (container.IsSelected) container.IsSelected = false;
                    ClearTreeSelection(container);
                }
        }

        private void SplitGroup_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: SplitDirection direction }) return;
            var windows = _viewModel.GetSplitTargets();
            if (!_viewModel.CanSplitSelectedGroup)
            {
                _viewModel.StatusText = _viewModel.SplitTargetDescription;
                _viewModel.OperationDetails = string.Empty;
                return;
            }
            WindowOperationResult result;
            using (_viewModel.LinkedDragService.SuspendForArrangement(windows.Select(w => w.Handle)))
                result = _viewModel.SplitArrangementService.Arrange(windows, direction);
            ShowOperationResult(direction == SplitDirection.SideBySide ? "Side by side" : "Stacked", result);
        }

        private void CascadeButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is WindowGroup group)
                ShowOperationResult("Cascade", _viewModel.PresetService.ApplyPreset(
                    new WindowPreset { EnableCascade = true }, new[] { group }));
        }
        // Row icon and inspector check box share these. The control's own IsChecked is only a request:
        // the binding shows the window's actual state again afterwards.
        private void PinButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Primitives.ToggleButton toggle && toggle.DataContext is WindowInfo info)
            {
                SetTopMostAndReport(info.Handle, !_viewModel.WindowService.IsTopMost(info.Handle));
                toggle.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, info.IsTopMost); // keeps the binding
            }
        }
        private void ClickThroughButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Primitives.ToggleButton toggle && toggle.DataContext is WindowInfo info)
            {
                SetClickThroughAndReport(info.Handle, !_viewModel.WindowService.IsClickThrough(info.Handle));
                toggle.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, info.IsClickThrough); // keeps the binding
            }
        }

        private string TitleOf(IntPtr hWnd, WindowInfo? info) => info != null ? $"'{info.Title}'" : "the front window";

        /// <summary>Sets Always on Top to the requested state, shows the actual state and reports the result.</summary>
        public bool SetTopMostAndReport(IntPtr hWnd, bool enabled)
        {
            bool ok = _viewModel.WindowService.SetTopMost(hWnd, enabled);
            var info = _viewModel.Windows.FirstOrDefault(w => w.Handle == hWnd);
            if (info != null) info.IsTopMost = _viewModel.WindowService.IsTopMost(hWnd);
            _viewModel.StatusText = !ok
                ? $"Could not turn Always on top {(enabled ? "on" : "off")} for {TitleOf(hWnd, info)}."
                : enabled ? $"Always on top ON: {TitleOf(hWnd, info)} stays above other windows."
                          : $"Always on top OFF: {TitleOf(hWnd, info)} is a normal window again.";
            return ok;
        }

        /// <summary>
        /// Sets click-through to the requested state and reports it. Turning it on says how to undo it and offers Undo,
        /// because the window then ignores every click and can look frozen.
        /// </summary>
        public bool SetClickThroughAndReport(IntPtr hWnd, bool enabled)
        {
            bool ok = _viewModel.WindowService.SetClickThrough(hWnd, enabled);
            var info = _viewModel.Windows.FirstOrDefault(w => w.Handle == hWnd);
            if (info != null) info.IsClickThrough = _viewModel.WindowService.IsClickThrough(hWnd);
            if (!ok)
            {
                _viewModel.StatusText = $"Could not turn click-through {(enabled ? "on" : "off")} for {TitleOf(hWnd, info)}.";
                return false;
            }
            if (enabled)
            {
                _viewModel.StatusText = $"Click-through ON: {TitleOf(hWnd, info)} now ignores mouse clicks. Undo here, click its highlighted button again, or press Ctrl+Alt+Shift+Esc.";
                _viewModel.OfferUndo(() => SetClickThroughAndReport(hWnd, false));
            }
            else _viewModel.StatusText = $"Click-through OFF: {TitleOf(hWnd, info)} can be clicked again.";
            return true;
        }

        private void ReleaseAllClickThrough_Click(object sender, RoutedEventArgs e) => ReleaseAllClickThrough();
        private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_viewModel != null && !_readingWindowState && !_viewModel.IsReadingWindowState && sender is Slider slider && (slider.IsMouseCaptureWithin || slider.IsKeyboardFocusWithin) && slider.DataContext is WindowInfo info)
            {
                System.Diagnostics.Debug.WriteLine($"[DEBUG] Slider changed for '{info.Title}' to {e.NewValue}");
                SetTransparency(info.Handle, (int)e.NewValue);
            }
        }
        private bool _readingWindowState;
        private void WindowWidthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => ResizeFromSlider(sender, e, true);
        private void WindowHeightSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => ResizeFromSlider(sender, e, false);
        private void ResizeFromSlider(object sender, RoutedPropertyChangedEventArgs<double> e, bool width)
        {
            if (_readingWindowState || _viewModel == null || _viewModel.IsReadingWindowState ||
                sender is not Slider slider || !(slider.IsMouseCaptureWithin || slider.IsKeyboardFocusWithin) ||
                slider.DataContext is not WindowInfo info) return;
            _readingWindowState = true;
            try
            {
                var before = _viewModel.WindowService.GetWindowPosition(info.Handle);
                bool success = _viewModel.WindowService.SetWindowSize(info.Handle, width ? (int)e.NewValue : before.Width,
                    width ? before.Height : (int)e.NewValue);
                _viewModel.WindowService.UpdateWindowPositionInfo(info);
                slider.SetCurrentValue(Slider.ValueProperty, (double)(width ? info.Width : info.Height));
                _viewModel.StatusText = success ? $"'{info.Title}' size: {info.Width} x {info.Height}"
                    : $"Could not resize '{info.Title}'; actual size: {info.Width} x {info.Height}";
                _viewModel.OperationDetails = string.Empty;
            }
            finally { _readingWindowState = false; }
        }

        private void BulkValueRequested(object? sender, IntegerValueRequest e)
        { _viewModel.BulkOpacityPercent = e.RequestedValue; e.ActualValue = _viewModel.BulkOpacityPercent; e.Success = true; }
        private void PresetValueRequested(object? sender, IntegerValueRequest e)
        {
            if (sender is IntegerEditor { DataContext: WindowPreset preset })
            { preset.Opacity = e.RequestedValue; e.ActualValue = preset.Opacity.Value; e.Success = true; }
        }
        private void GroupValueRequested(object? sender, IntegerValueRequest e)
        {
            if (_viewModel.IsReadingWindowState || sender is not IntegerEditor { DataContext: WindowGroup group }) return;
            group.OpacityTarget = e.RequestedValue;
            var result = ApplyGroupOpacity(group, e.RequestedValue);
            e.Success = result.Failed == 0; e.ActualValue = group.OpacityTarget; e.Message = group.OpacitySummary;
        }
        private void WindowValueRequested(object? sender, IntegerValueRequest e)
        {
            if (_readingWindowState || _viewModel.IsReadingWindowState || sender is not IntegerEditor { DataContext: WindowInfo info } editor) return;
            if (Equals(editor.Tag, "Opacity"))
            {
                e.Success = SetTransparency(info.Handle, e.RequestedValue); e.ActualValue = info.Opacity;
                _viewModel.StatusText = e.Success ? $"'{info.Title}' actual opacity: {info.Opacity}%" : "Could not change opacity; actual value reloaded.";
            }
            else
            {
                _readingWindowState = true;
                try
                {
                    var before = _viewModel.WindowService.GetWindowPosition(info.Handle);
                    bool width = Equals(editor.Tag, "Width");
                    e.Success = _viewModel.WindowService.SetWindowSize(info.Handle, width ? e.RequestedValue : before.Width, width ? before.Height : e.RequestedValue);
                    _viewModel.WindowService.UpdateWindowPositionInfo(info);
                    e.ActualValue = width ? info.Width : info.Height;
                    _viewModel.StatusText = e.Success ? $"'{info.Title}' size: {info.Width} x {info.Height}" : $"Could not resize '{info.Title}'; actual size: {info.Width} x {info.Height}";
                }
                finally { _readingWindowState = false; }
            }
            e.Message = _viewModel.StatusText; _viewModel.OperationDetails = string.Empty;
        }

        // --- Group Bulk Control Event Handlers ---
        private WindowOperationResult ApplyGroupOpacity(WindowGroup group, int opacity)
        {
            group.OpacityTarget = opacity;
            var result = new WindowOperationResult();
            foreach (var window in group.Windows)
                if (SetTransparency(window.Handle, opacity)) result.Succeeded++; else result.Failed++;
            ShowOperationResult($"Group '{group.Name}' opacity", result);
            return result;
        }

        private void GroupOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (sender is Slider slider && (slider.IsMouseCaptureWithin || slider.IsKeyboardFocusWithin) && slider.Tag is WindowGroup group)
                ApplyGroupOpacity(group, (int)e.NewValue);
        }

        private void GroupResetOpacity_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is WindowGroup group) ApplyGroupOpacity(group, 100);
        }

        private void GroupSizeApply_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is WindowGroup group)
            {
                // The inputs are bound to the group: they start from the first window's actual size.
                if (!int.TryParse(group.SizeWidthText, out int width) || !int.TryParse(group.SizeHeightText, out int height)
                    || width <= 0 || height <= 0 || width > 16384 || height > 16384)
                { _viewModel.StatusText = "Enter whole numbers from 1 to 16384 for both group dimensions (px); no windows were changed."; return; }

                var result = new WindowOperationResult();
                foreach (var window in group.Windows)
                {
                    bool changed = _viewModel.WindowService.SetWindowSize(window.Handle, width, height);
                    _viewModel.WindowService.UpdateWindowPositionInfo(window);
                    if (changed) result.Succeeded++;
                    else { result.Failed++; result.Details.Add($"'{window.Title}': actual {window.Width} x {window.Height} px"); }
                }
                // Show what the windows actually became, not the request.
                group.SyncSizeInputs(force: true);
                ShowOperationResult("Group resize", result);
            }
        }

        private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
        {
            _themeService.ToggleExplicit();
            PersistThemeMode();
        }

        private void ThemePreference_Checked(object sender, RoutedEventArgs e)
        {
            if (_syncingThemeControls || sender is not RadioButton { Tag: ThemePreference mode } || mode == _themeService.Mode) return;
            _themeService.SetMode(mode);
            PersistThemeMode();
        }

        private void PersistThemeMode()
        {
            _settingsService.Settings.Theme = _themeService.Mode.ToString();
            _viewModel.StatusText = _settingsService.SaveSettings()
                ? $"Theme: {_themeService.Describe()} (saved)" : _settingsService.LastError!;
            _viewModel.OperationDetails = string.Empty;
        }

        private void ThemeService_ThemeChanged(object? sender, EventArgs e)
        {
            _syncingThemeControls = true;
            try
            {
                ThemeSystemRadio.IsChecked = _themeService.Mode == ThemePreference.System;
                ThemeLightRadio.IsChecked = _themeService.Mode == ThemePreference.Light;
                ThemeDarkRadio.IsChecked = _themeService.Mode == ThemePreference.Dark;
            }
            finally { _syncingThemeControls = false; }
            ThemeStatusText.Text = _themeService.Mode == ThemePreference.System
                ? $"Following Windows (currently {_themeService.EffectiveTheme})."
                : $"{_themeService.Mode} is kept even when Windows changes its theme.";
            ThemeToggleButton.ToolTip = $"Theme: {_themeService.Describe()}. Click to switch to {(_themeService.EffectiveTheme == Services.Theme.Dark ? "Light" : "Dark")}.";
        }

        // --- Drag & Drop Event Handlers ---
        private void WindowItem_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed && sender is Grid grid && grid.Tag is WindowInfo windowInfo)
            {
                // スライダーやToggleButton上ではD&Dを開始しない
                var source = e.OriginalSource as DependencyObject;
                while (source != null && source != grid)
                {
                    if (source is Slider || source is System.Windows.Controls.Primitives.ToggleButton ||
                        source is System.Windows.Controls.Primitives.Thumb || source is Button ||
                        source is TextBox || source is ComboBox || source is IntegerEditor)
                    {
                        return; // コントロール操作中はD&Dしない
                    }
                    source = VisualTreeHelper.GetParent(source);
                }

                DragDrop.DoDragDrop(grid, windowInfo, DragDropEffects.Move);
            }
        }

        private void GroupHeader_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(WindowInfo)))
            {
                e.Effects = DragDropEffects.Move;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void GroupHeader_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(typeof(WindowInfo)) is WindowInfo window && sender is FrameworkElement element && element.Tag is WindowGroup group)
            {
                _viewModel.GroupingService.AddToGroup(group, window);
                _viewModel.NotifySplitTargetChanged();
                _viewModel.StatusText = _viewModel.PresetService.SavePresets()
                    ? $"Moved '{window.Title}' to '{group.Name}'" : _viewModel.PresetService.LastError!;
            }
            e.Handled = true;
        }

        // --- Tray Icon ---
        private void TrayButton_Click(object sender, RoutedEventArgs e) { if(MyNotifyIcon != null) { Hide(); MyNotifyIcon.Visibility = Visibility.Visible; } }
        private void ShowWindow() { if(MyNotifyIcon != null) { Show(); WindowState = WindowState.Normal; Activate(); MyNotifyIcon.Visibility = Visibility.Visible; } }
        private void NotifyIcon_DoubleClick(object sender, RoutedEventArgs e) { ShowWindow(); }
        private void ShowMenuItem_Click(object sender, RoutedEventArgs e) { ShowWindow(); }
        private void ExitMenuItem_Click(object sender, RoutedEventArgs e) => ExitApplication();

        /// <summary>Exits like the tray's Exit (settings are saved); used by <c>WindowSlu.exe --exit</c>.</summary>
        public void ExitApplication() { _exiting = true; Close(); }

        /// <summary>Another launch (Start menu, desktop shortcut) found this copy running: show it instead.</summary>
        public void ShowFromAnotherLaunch()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Topmost = true; Topmost = false; // bring it above the window that was active
            if (MyNotifyIcon != null) MyNotifyIcon.Visibility = Visibility.Visible;
        }

        /// <summary>Makes every managed window clickable again (tray, hotkey). Windows that were not click-through are untouched.</summary>
        public WindowOperationResult ReleaseAllClickThrough()
        {
            var result = new WindowOperationResult();
            foreach (var window in _viewModel.Windows.ToList())
            {
                if (!_viewModel.WindowService.IsClickThrough(window.Handle)) continue;
                if (_viewModel.WindowService.SetClickThrough(window.Handle, false)) result.Succeeded++;
                else { result.Failed++; result.Details.Add($"'{window.Title}' is still click-through"); }
                window.IsClickThrough = _viewModel.WindowService.IsClickThrough(window.Handle);
            }
            if (result.Succeeded + result.Failed == 0) { _viewModel.StatusText = "Release click-through: no managed window was click-through."; }
            else ShowOperationResult("Release click-through", result);
            // The window may be hidden in the tray during an emergency: say what happened there too.
            if (!IsVisible && MyNotifyIcon != null)
                MyNotifyIcon.ShowBalloonTip("WindowSlu", _viewModel.StatusText, Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);
            return result;
        }

        // --- Startup and tray settings ---
        private void TrayPreference_Click(object sender, RoutedEventArgs e)
        {
            // Bound check boxes already changed the setting; save it now so it survives a crash.
            _viewModel.StatusText = _settingsService.SaveSettings()
                ? $"Tray: close button {(_settingsService.Settings.CloseToTray ? "hides to the tray" : "exits")}; start {(_settingsService.Settings.StartMinimized ? "hidden in the tray" : "with the window shown")} (saved)."
                : _settingsService.LastError!;
        }

        private void StartWithWindows_Click(object sender, RoutedEventArgs e)
        {
            bool requested = StartWithWindowsCheck.IsChecked == true;
            bool ok = Startup.SetEnabled(requested, out string message);
            _viewModel.StatusText = ok ? message : message.StartsWith("Could not") || message.StartsWith("Cannot") ? message : "Could not change start with Windows; the actual state is shown.";
            RefreshStartupControls();
        }

        /// <summary>Shows the registry's actual state: the check box is on only when this copy is registered.</summary>
        private void RefreshStartupControls()
        {
            StartWithWindowsCheck.IsChecked = Startup.State == StartupState.Registered;
            StartupStatusText.Text = Startup.Describe();
        }

        private void SetAllWindowsOpacity(int opacity)
        {
            var result = new WindowOperationResult();
            foreach (var window in _viewModel.Windows.ToList())
            {
                if (SetTransparency(window.Handle, opacity)) result.Succeeded++;
                else result.Failed++;
            }
            ShowOperationResult($"Opacity {opacity}%", result);
        }

        private void RefreshPresetsSubmenu(MenuItem presetsMenu)
        {
            presetsMenu.Items.Clear();
            if (_viewModel.PresetService.Presets.Count == 0)
            {
                presetsMenu.Items.Add(new MenuItem { Header = "(No presets)", IsEnabled = false });
                return;
            }
            foreach (var preset in _viewModel.PresetService.Presets)
            {
                var item = new MenuItem { Header = preset.Name, Tag = preset };
                item.Click += (s, e) =>
                {
                    if (s is MenuItem mi && mi.Tag is WindowPreset p)
                    {
                        ShowOperationResult($"Preset '{p.Name}'", _viewModel.PresetService.ApplyPreset(p, _viewModel.WindowGroups));
                    }
                };
                presetsMenu.Items.Add(item);
            }
        }

        private void RefreshLayoutsSubmenu(MenuItem layoutsMenu)
        {
            layoutsMenu.Items.Clear();
            if (_viewModel.LayoutService.Layouts.Count == 0)
            {
                layoutsMenu.Items.Add(new MenuItem { Header = "(No layouts)", IsEnabled = false });
                return;
            }
            foreach (var layout in _viewModel.LayoutService.Layouts)
            {
                var item = new MenuItem { Header = layout.Name, Tag = layout };
                item.Click += (s, e) =>
                {
                    if (s is MenuItem mi && mi.Tag is WindowLayout l)
                    {
                        _viewModel.LayoutService.RestoreLayout(l, _viewModel.Windows);
                        ShowOperationResult($"Layout '{l.Name}'", _viewModel.LayoutService.LastRestoreResult);
                    }
                };
                layoutsMenu.Items.Add(item);
            }
        }

        // --- Preset Event Handlers ---
        private void ApplyPreset_Click(object sender, RoutedEventArgs e)
        {
            if (PresetComboBox.SelectedItem is not WindowPreset)
            { _viewModel.StatusText = "Select a preset to apply."; _viewModel.OperationDetails = string.Empty; return; }
            if (PresetComboBox.SelectedItem is WindowPreset preset)
                ShowOperationResult($"Preset '{preset.Name}'", _viewModel.PresetService.ApplyPreset(
                    preset, _viewModel.WindowGroups, _viewModel.SelectedGroup, _selectedWindowInfo));
        }

        private void NewPreset_Click(object sender, RoutedEventArgs e)
        {
            var preset = _viewModel.PresetService.CreatePreset($"Preset {_viewModel.PresetService.Presets.Count + 1}");
            PresetComboBox.SelectedItem = preset;
            _viewModel.StatusText = _viewModel.PresetService.LastError ?? $"Created new preset: {preset.Name}";
        }

        private void DeletePreset_Click(object sender, RoutedEventArgs e)
        {
            if (PresetComboBox.SelectedItem is WindowPreset preset)
            {
                if (_viewModel.PresetService.DeletePreset(preset.Id))
                {
                    _hotkeyService?.UnregisterPresetHotkey(preset.Id);
                    PresetComboBox.SelectedItem = null;
                    _viewModel.StatusText = $"Deleted preset '{preset.Name}'. Undo is available below.";
                    _viewModel.OfferUndo(() => UndoPresetDelete(preset)); // this preset, not whatever was deleted last
                }
                else { PresetComboBox.SelectedItem = preset; _viewModel.StatusText = _viewModel.PresetService.LastError ?? "Delete failed."; }
                _viewModel.OperationDetails = string.Empty;
            }
        }

        /// <summary>
        /// ホットキー入力用のキー入力ハンドラ
        /// </summary>
        private void HotKeyTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not System.Windows.Controls.TextBox textBox) return;
            if (PresetComboBox.SelectedItem is not WindowPreset preset) return;

            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab) return; // Tab / Shift+Tab leave the editor without changing the assignment.
            e.Handled = true;

            // 修飾キーのみの場合は無視
            if (key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LWin || key == Key.RWin)
            {
                return;
            }

            // Escapeでクリア
            if (key == Key.Escape)
            {
                preset.HotKey = null;
                _hotkeyService?.UnregisterPresetHotkey(preset.Id);
                _viewModel.StatusText = _viewModel.PresetService.SavePresets() ? "Hotkey cleared and saved" : _viewModel.PresetService.LastError!;
                return;
            }

            // ホットキー文字列を構築
            var parts = new List<string>();
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            parts.Add(key.ToString());

            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) parts.Insert(0, "Win");
            var hotKeyString = string.Join("+", parts);
            TrySetPresetHotkey(preset, hotKeyString);
            textBox.Text = preset.HotKey ?? string.Empty;
        }

        private void UndoPresetDelete_Click(object sender, RoutedEventArgs e) => UndoPresetDelete(null);

        /// <param name="target">The preset a history entry deleted; null for the Presets tab's Undo (latest deletion).</param>
        private void UndoPresetDelete(WindowPreset? target)
        {
            if (target != null && !_viewModel.PresetService.IsDeleted(target))
            { _viewModel.StatusText = $"Preset '{target.Name}' was already restored."; return; }
            if (!_viewModel.PresetService.UndoDelete(target, out var preset))
            { _viewModel.StatusText = _viewModel.PresetService.LastError ?? "Nothing to undo."; return; }
            PresetComboBox.SelectedItem = preset;
            bool registered = _hotkeyService == null || string.IsNullOrWhiteSpace(preset!.HotKey) || _hotkeyService.RegisterPresetHotkey(preset.Id, preset.HotKey);
            _viewModel.StatusText = $"Restored preset '{preset!.Name}' and saved." + (registered ? "" : " Hotkey conflict: " + string.Join("; ", _hotkeyService!.LastRegistrationErrors));
        }
        private void UndoLayoutDelete_Click(object sender, RoutedEventArgs e) => UndoLayoutDelete(null);

        /// <param name="target">The layout a history entry deleted; null for the Layouts tab's Undo (latest deletion).</param>
        private void UndoLayoutDelete(WindowLayout? target)
        {
            if (target != null && !_viewModel.LayoutService.IsDeleted(target))
            { _viewModel.StatusText = $"Layout '{target.Name}' was already restored."; return; }
            if (!_viewModel.LayoutService.UndoDelete(target, out var layout))
            { _viewModel.StatusText = _viewModel.LayoutService.LastError ?? "Nothing to undo."; return; }
            LayoutComboBox.SelectedItem = layout;
            _viewModel.StatusText = $"Restored layout '{layout!.Name}' and saved.";
        }

        private bool TrySetPresetHotkey(WindowPreset preset, string hotkey)
        {
            if (_hotkeyService != null && !_hotkeyService.RegisterPresetHotkey(preset.Id, hotkey))
            {
                _viewModel.StatusText = string.Join("; ", _hotkeyService.LastRegistrationErrors);
                return false;
            }
            preset.HotKey = hotkey;
            bool saved = _viewModel.PresetService.SavePresets();
            _viewModel.StatusText = saved
                ? $"Hotkey '{hotkey}' saved" + (_hotkeyService == null ? " (enable Hotkeys in Settings to activate)" : "")
                : _viewModel.PresetService.LastError!;
            return saved;
        }

        private void ClearPresetGroup_Click(object sender, RoutedEventArgs e)
        {
            if (PresetComboBox.SelectedItem is WindowPreset preset) preset.TargetGroupId = null;
        }

        private void SavePresets_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.StatusText = _viewModel.PresetService.SavePresets() ? "Presets and groups saved" : _viewModel.PresetService.LastError!;
        }

        // --- Layout Event Handlers ---
        private void RestoreLayout_Click(object sender, RoutedEventArgs e)
        {
            if (LayoutComboBox.SelectedItem is WindowLayout layout)
            {
                _viewModel.LayoutService.RestoreLayout(layout, _viewModel.Windows);
                ShowOperationResult($"Layout '{layout.Name}'", _viewModel.LayoutService.LastRestoreResult);
            }
            else
            {
                _viewModel.StatusText = "Please select a layout to restore";
            }
        }

        private void CaptureLayout_Click(object sender, RoutedEventArgs e)
        {
            string layoutName = $"Layout {_viewModel.LayoutService.Layouts.Count + 1}";
            var layout = _viewModel.LayoutService.CaptureCurrentLayout(layoutName, _viewModel.Windows);
            LayoutComboBox.SelectedItem = layout;
            _viewModel.StatusText = _viewModel.LayoutService.LastError ?? $"Captured '{layout.Name}' ({layout.Entries.Count} windows)";
        }

        private void DeleteLayout_Click(object sender, RoutedEventArgs e)
        {
            if (LayoutComboBox.SelectedItem is WindowLayout layout)
            {
                if (_viewModel.LayoutService.DeleteLayout(layout.Id))
                {
                    LayoutComboBox.SelectedItem = null;
                    _viewModel.StatusText = $"Deleted layout '{layout.Name}'. Undo is available below.";
                    _viewModel.OfferUndo(() => UndoLayoutDelete(layout)); // this layout, not whatever was deleted last
                }
                else { LayoutComboBox.SelectedItem = layout; _viewModel.StatusText = _viewModel.LayoutService.LastError ?? "Delete failed."; }
                _viewModel.OperationDetails = string.Empty;
            }
        }

        private void UpdateLayout_Click(object sender, RoutedEventArgs e)
        {
            if (LayoutComboBox.SelectedItem is WindowLayout layout)
            {
                _viewModel.LayoutService.UpdateLayout(layout, _viewModel.Windows);
                _viewModel.StatusText = _viewModel.LayoutService.LastError ?? $"Updated layout '{layout.Name}'";
            }
            else
            {
                _viewModel.StatusText = "Please select a layout to update";
            }
        }

        private void SaveLayouts_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.StatusText = _viewModel.LayoutService.SaveLayouts() ? "Layouts saved" : _viewModel.LayoutService.LastError!;
        }


        private void ShowOperationResult(string action, WindowOperationResult result)
        {
            _viewModel.StatusText = $"{action}: {result.Summary}";
            _viewModel.OperationDetails = string.Join(Environment.NewLine, result.Details);
        }

        private void NewGroup_Click(object sender, RoutedEventArgs e)
        {
            string name = GroupNameTextBox.Text.Trim();
            if (name.Length == 0) { _viewModel.StatusText = "Enter a group name."; return; }
            var windows = _selectedWindowInfo == null ? Array.Empty<WindowInfo>() : new[] { _selectedWindowInfo };
            var group = _viewModel.GroupingService.CreateManualGroup(name, windows);
            _viewModel.SelectedGroup = group;
            _viewModel.SelectedWindow = null; _selectedWindowInfo = null;
            _viewModel.StatusText = _viewModel.PresetService.SavePresets() ? $"Created group '{name}'" : _viewModel.PresetService.LastError!;
        }

        private void RenameGroup_Click(object sender, RoutedEventArgs e)
        {
            var group = _viewModel.SelectedGroup;
            string name = GroupNameTextBox.Text.Trim();
            if (group?.Type != GroupType.Manual || name.Length == 0) { _viewModel.StatusText = "Select a manual group and enter its new name."; return; }
            _viewModel.GroupingService.RenameGroup(group, name);
            _viewModel.StatusText = _viewModel.PresetService.SavePresets() ? $"Renamed group to '{name}'" : _viewModel.PresetService.LastError!;
        }

        private void DeleteGroup_Click(object sender, RoutedEventArgs e)
        {
            var group = _viewModel.SelectedGroup;
            if (group?.Type != GroupType.Manual) { _viewModel.StatusText = "Select a manual group to delete."; return; }
            _viewModel.GroupingService.DeleteGroup(group);
            _viewModel.SelectedGroup = null;
            _viewModel.GroupingService.UpdateGroups(_viewModel.Windows);
            _viewModel.StatusText = _viewModel.PresetService.SavePresets() ? "Group deleted; windows returned to automatic groups." : _viewModel.PresetService.LastError!;
        }

        private void CapturePreset_Click(object sender, RoutedEventArgs e)
        {
            WindowPreset preset;
            if (_viewModel.SelectedGroup is WindowGroup group && group.Windows.Count > 0)
                preset = _viewModel.PresetService.CreatePresetFromGroup(group, group.Name + " preset");
            else if (_selectedWindowInfo != null)
                preset = _viewModel.PresetService.CreatePresetFromWindow(_selectedWindowInfo, _selectedWindowInfo.ProcessName + " preset");
            else { _viewModel.StatusText = "Select a window or non-empty group in Windows first."; return; }
            PresetComboBox.SelectedItem = preset;
            _viewModel.StatusText = _viewModel.PresetService.LastError ?? $"Captured preset '{preset.Name}'";
        }

        private void SavePreferences_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.StatusText = _settingsService.SaveSettings() ? "Preferences saved" : _settingsService.LastError!;
        }

        // --- Hotkey Event Handlers ---
        private void EditHotkey_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is HotkeySetting setting)
            {
                // シンプルな編集ダイアログ
                var dialog = new Window
                {
                    Title = $"Edit Hotkey for {setting.Action}",
                    Width = 300,
                    Height = 200,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Owner = this
                };

                dialog.SetResourceReference(Window.BackgroundProperty, "BackgroundColor");
                dialog.SetResourceReference(Window.ForegroundProperty, "ForegroundColor");
                var stackPanel = new StackPanel { Margin = new Thickness(10) };
                stackPanel.SetResourceReference(Panel.BackgroundProperty, "BackgroundColor");
                var instructionText = new TextBlock
                {
                    Text = "Press the key combination you want to assign:",
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 10)
                };
                stackPanel.Children.Add(instructionText);

                var originalKey = setting.Key;
                var originalModifiers = setting.Modifiers;
                var originalKeys = setting.Keys;
                bool accepted = false;
                var keyTextBox = new TextBox
                {
                    IsReadOnly = true,
                    Text = setting.Keys,
                    Margin = new Thickness(0, 0, 0, 10)
                };
                stackPanel.Children.Add(keyTextBox);

                var buttonPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                var okButton = new Button { Content = "OK", Width = 60, Margin = new Thickness(5, 0, 0, 0) };
                var cancelButton = new Button { Content = "Cancel", Width = 60, Margin = new Thickness(5, 0, 0, 0) };
                buttonPanel.Children.Add(okButton);
                buttonPanel.Children.Add(cancelButton);
                stackPanel.Children.Add(buttonPanel);

                dialog.Content = stackPanel;

                KeyEventHandler keyDownHandler = null!;
                keyDownHandler = (s, args) =>
                {
                    var modifiers = Keyboard.Modifiers;
                    var key = args.Key;
                    if (key == Key.System) key = args.SystemKey; // Alt+Tab etc.

                    // 修飾キー単体は無視
                    if (key == Key.LeftShift || key == Key.RightShift ||
                        key == Key.LeftCtrl || key == Key.RightCtrl ||
                        key == Key.LeftAlt || key == Key.RightAlt)
                    {
                        return;
                    }

                    // 修飾キーなしのホットキーは無効化（a など単独キーで OS 全体をブロックしないため）
                    if (modifiers == ModifierKeys.None)
                    {
                        _viewModel.StatusText = "Hotkeys must include Ctrl, Alt, or Shift.";
                        return;
                    }

                    var keyString = "";
                    if ((modifiers & ModifierKeys.Control) != 0) keyString += "Ctrl+";
                    if ((modifiers & ModifierKeys.Alt) != 0) keyString += "Alt+";
                    if ((modifiers & ModifierKeys.Shift) != 0) keyString += "Shift+";
                    keyString += key.ToString();

                    keyTextBox.Text = keyString;
                    setting.Keys = keyString;
                    setting.Modifiers = modifiers;
                    setting.Key = key;
                };

                keyTextBox.KeyDown += keyDownHandler;

                okButton.Click += (s, args) =>
                {
                    accepted = true;
                    dialog.Close();
                };

                cancelButton.Click += (s, args) =>
                {
                    dialog.Close();
                };

                dialog.ShowDialog();

                keyTextBox.KeyDown -= keyDownHandler;
                if (!accepted)
                {
                    // Cancel or closing the dialog keeps the previous assignment.
                    setting.Key = originalKey; setting.Modifiers = originalModifiers; setting.Keys = originalKeys;
                }
                else if (setting.Key != originalKey || setting.Modifiers != originalModifiers)
                {
                    setting.SetRegistration(HotkeyRegistrationState.Pending, $"Changed to {setting.Keys}. Save Hotkeys to register it.");
                }
                setting.NotifyKeysChanged();
            }
        }

        private void SaveHotkeys_Click(object sender, RoutedEventArgs e)
        {
            HotkeySettingsList.Items.Refresh();
            if (!_settingsService.SaveSettings()) { _viewModel.StatusText = _settingsService.LastError!; return; }
            if (_enableSystemHooks && _settingsService.Settings.HotkeysEnabled)
            {
                if (_hotkeyService == null)
                {
                    _hotkeyService = new HotkeyService(_hwnd, _settingsService, HandleHotkey);
                    RegisterAllPresetHotkeys();
                }
                else
                {
                    _hotkeyService.ReloadSettings();
                    _viewModel.StatusText = _hotkeyService.LastRegistrationErrors.Count == 0
                        ? "Hotkeys enabled and saved" : string.Join("; ", _hotkeyService.LastRegistrationErrors);
                }
            }
            else
            {
                _hotkeyService?.Dispose(); _hotkeyService = null;
                HotkeyService.MarkGloballyOff(_settingsService.Settings.HotkeySettings);
                _viewModel.StatusText = "Hotkeys disabled and saved";
            }
        }

        private void HotkeyEnabled_Click(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox { DataContext: HotkeySetting setting })
                setting.SetRegistration(HotkeyRegistrationState.Pending, setting.IsEnabled
                    ? "Turned on. Save Hotkeys to register it." : "Turned off. Save Hotkeys to release it.");
        }

        private void ResetHotkeys_Click(object sender, RoutedEventArgs e)
        {
            _settingsService.Settings.HotkeySettings = ApplicationSettings.CreateDefaultHotkeys();
            HotkeySettingsList.ItemsSource = _settingsService.Settings.HotkeySettings;
            SaveHotkeys_Click(sender, e);
        }

        // --- Bulk Window Operations ---
        private void SetAllTo80Percent_Click(object sender, RoutedEventArgs e)
        {
            ApplyBulkOpacity(_viewModel.BulkOpacityPercent);
        }

        private void SetAllTo100Percent_Click(object sender, RoutedEventArgs e) => SetAllWindowsOpacity(100);

        private void ApplyBulkOpacity(int opacity)
        {
            var result = new WindowOperationResult();
            foreach (var window in _viewModel.GetOpacityTargets())
                if (SetTransparency(window.Handle, opacity)) result.Succeeded++; else result.Failed++;
            ShowOperationResult($"{_viewModel.OpacityTargetDescription}: opacity {opacity}%", result);
        }

        // --- Display presets ---

        /// <summary>How long the "Keep these display settings?" prompt waits before reverting.</summary>
        public TimeSpan DisplayConfirmTimeout { get; set; } = DisplayConfirmWindow.DefaultTimeout;

        /// <summary>The open "Keep these display settings?" prompt, if any.</summary>
        public DisplayConfirmWindow? PendingDisplayConfirmation { get; private set; }

        private void SystemEvents_DisplaySettingsChanged(object? sender, EventArgs e) =>
            Dispatcher.BeginInvoke(new Action(() => { if (PendingDisplayConfirmation == null) _viewModel.Display.RefreshDisplays(); }));

        /// <summary>Applies a display preset (Display tab, tray, hotkey) and, when the preset asks for it, starts the keep/revert prompt.</summary>
        public DisplayApplyResult ApplyDisplayPreset(DisplayPreset preset)
        {
            // A newer change replaces an unanswered prompt: the earlier change counts as kept, and Restore previous now goes back to it.
            if (PendingDisplayConfirmation is { } earlier)
            {
                earlier.Decided -= DisplayConfirmation_Decided;
                PendingDisplayConfirmation = null;
                earlier.Keep();
            }
            var result = _viewModel.Display.Service.Apply(preset);
            var display = _viewModel.Display;
            var selected = display.SelectedPreset;
            display.RefreshDisplays();
            display.SelectedPreset = selected;
            ShowOperationResult($"Display preset '{preset.Name}'", result);
            NotifyWhileHidden(_viewModel.StatusText);
            if (preset.ConfirmWithRevert && result.Changed > 0)
            {
                var prompt = new DisplayConfirmWindow(preset.Name, DisplayConfirmTimeout);
                prompt.Decided += DisplayConfirmation_Decided;
                PendingDisplayConfirmation = prompt;
                prompt.Show();
            }
            return result;
        }

        private void DisplayConfirmation_Decided(object? sender, bool keep)
        {
            if (sender is DisplayConfirmWindow prompt) prompt.Decided -= DisplayConfirmation_Decided;
            PendingDisplayConfirmation = null;
            if (keep) { _viewModel.StatusText = "Display settings kept."; return; }
            bool timedOut = sender is DisplayConfirmWindow { TimedOut: true };
            RestoreDisplaySettings(timedOut ? "Display settings reverted (no answer)" : "Display settings reverted");
        }

        /// <summary>Goes back to the display settings before the latest display preset (Display tab, tray, hotkey, prompt).</summary>
        public DisplayApplyResult RestoreDisplaySettings(string action = "Restore previous display settings")
        {
            if (PendingDisplayConfirmation is { } pending)
            {
                pending.Decided -= DisplayConfirmation_Decided;
                PendingDisplayConfirmation = null;
                pending.Revert(); // closes the prompt; the restore happens below
            }
            var result = _viewModel.Display.Service.RestorePrevious();
            var display = _viewModel.Display;
            var selected = display.SelectedPreset;
            display.RefreshDisplays();
            display.SelectedPreset = selected;
            ShowOperationResult(action, result);
            NotifyWhileHidden(_viewModel.StatusText);
            return result;
        }

        /// <summary>A hotkey or tray action while WindowSlu is hidden: say what happened in a balloon as well.</summary>
        private void NotifyWhileHidden(string message)
        {
            if (!IsVisible && MyNotifyIcon != null)
                MyNotifyIcon.ShowBalloonTip("WindowSlu", message, Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);
        }

        private bool SaveDisplayPresets(DisplayPreset? preset)
        {
            bool saved = _viewModel.Display.Store.Save();
            _viewModel.StatusText = saved
                ? (preset == null ? "Display presets saved" : $"Display preset '{preset.Name}': saved")
                : _viewModel.Display.Store.LastError ?? "Could not save display presets.";
            return saved;
        }

        private void RefreshDisplayPresetsSubmenu(MenuItem menu)
        {
            menu.Items.Clear();
            if (_viewModel.Display.Store.Presets.Count == 0)
            {
                menu.Items.Add(new MenuItem { Header = "(No display presets)", IsEnabled = false });
                return;
            }
            foreach (var preset in _viewModel.Display.Store.Presets)
            {
                var item = new MenuItem { Header = preset.Name, Tag = preset };
                if (!string.IsNullOrWhiteSpace(preset.HotKey)) item.InputGestureText = preset.HotKey;
                item.Click += (s, e) => { if (s is MenuItem { Tag: DisplayPreset p }) ApplyDisplayPreset(p); };
                menu.Items.Add(item);
            }
        }

        private void RefreshDisplays_Click(object sender, RoutedEventArgs e)
        {
            var display = _viewModel.Display;
            var selected = display.SelectedPreset;
            display.RefreshDisplays();
            display.SelectedPreset = selected;
            _viewModel.StatusText = display.DisplaysStatus;
        }

        private void ApplyDisplayPreset_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.Display.SelectedPreset is { } preset) ApplyDisplayPreset(preset);
            else _viewModel.StatusText = "Select a display preset first.";
        }

        private void CaptureDisplayPreset_Click(object sender, RoutedEventArgs e)
        {
            var display = _viewModel.Display;
            display.RefreshDisplays();
            if (display.Displays.Count == 0) { _viewModel.StatusText = "Could not capture: " + display.DisplaysStatus; return; }
            var preset = display.Service.Capture(display.Store.UniqueName(display.Store.Presets.Count == 0 ? "Remote" : "Display preset"));
            if (!display.Store.Add(preset)) { _viewModel.StatusText = display.Store.LastError ?? "Could not save display presets."; return; }
            display.SelectedPreset = preset;
            _viewModel.StatusText = $"Captured display preset '{preset.Name}' ({preset.Entries.Count} display{(preset.Entries.Count == 1 ? "" : "s")}). Rename it and change values below.";
        }

        private void DeleteDisplayPreset_Click(object sender, RoutedEventArgs e)
        {
            var display = _viewModel.Display;
            if (display.SelectedPreset is not { } preset) return;
            if (!display.Store.Delete(preset.Id)) { _viewModel.StatusText = display.Store.LastError ?? "Delete failed."; return; }
            _hotkeyService?.UnregisterPresetHotkey(preset.Id);
            display.SelectedPreset = null;
            _viewModel.StatusText = $"Deleted display preset '{preset.Name}'. Undo is available below.";
            _viewModel.OfferUndo(() => UndoDisplayPresetDelete(preset));
        }

        private void UndoDisplayPresetDelete_Click(object sender, RoutedEventArgs e) => UndoDisplayPresetDelete(null);

        private void UndoDisplayPresetDelete(DisplayPreset? target)
        {
            var store = _viewModel.Display.Store;
            if (target != null && !store.IsDeleted(target)) { _viewModel.StatusText = $"Display preset '{target.Name}' was already restored."; return; }
            if (!store.UndoDelete(target, out var preset)) { _viewModel.StatusText = store.LastError ?? "Nothing to undo."; return; }
            _viewModel.Display.SelectedPreset = preset;
            bool registered = _hotkeyService == null || string.IsNullOrWhiteSpace(preset!.HotKey)
                || _hotkeyService.RegisterPresetHotkey(preset.Id, preset.HotKey, HotkeyAction.ApplyDisplayPreset);
            _viewModel.StatusText = $"Restored display preset '{preset!.Name}' and saved." + (registered ? "" : " Hotkey conflict: " + string.Join("; ", _hotkeyService!.LastRegistrationErrors));
        }

        private void RestoreDisplay_Click(object sender, RoutedEventArgs e) => RestoreDisplaySettings();

        private void DisplayPresetName_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_viewModel.Display.SelectedPreset is { } preset) SaveDisplayPresets(preset);
        }

        private void DisplayConfirm_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.Display.SelectedPreset is { } preset) SaveDisplayPresets(preset);
        }

        private void RemoveDisplayEntry_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: DisplayEntryEditor editor }) _viewModel.Display.RemoveEntry(editor);
        }

        private void DisplayHotKeyTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_viewModel.Display.SelectedPreset is not { } preset) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab) return; // Tab leaves the box without changing the assignment.
            e.Handled = true;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            SetDisplayPresetHotkey(preset, key == Key.Escape ? null : HotkeyText(Keyboard.Modifiers, key));
        }

        /// <summary>"Ctrl+Alt+Shift+1" style text, the format preset hotkeys are saved in.</summary>
        public static string HotkeyText(ModifierKeys modifiers, Key key)
        {
            var parts = new List<string>();
            if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            parts.Add(key.ToString());
            return string.Join("+", parts);
        }

        /// <summary>Assigns (or clears with null) a display preset hotkey; with hotkeys on it is registered first and kept only if Windows accepts it.</summary>
        public bool SetDisplayPresetHotkey(DisplayPreset preset, string? hotkey)
        {
            if (hotkey == null)
            {
                preset.HotKey = null;
                _hotkeyService?.UnregisterPresetHotkey(preset.Id);
                return SaveDisplayPresets(preset);
            }
            if (!hotkey.Contains('+'))
            {
                _viewModel.StatusText = $"Could not use '{hotkey}': a display preset hotkey needs Ctrl, Alt, Shift or Win.";
                return false;
            }
            if (_hotkeyService != null && !_hotkeyService.RegisterPresetHotkey(preset.Id, hotkey, HotkeyAction.ApplyDisplayPreset))
            {
                _viewModel.StatusText = "Could not use the hotkey: " + string.Join("; ", _hotkeyService.LastRegistrationErrors);
                return false;
            }
            preset.HotKey = hotkey;
            bool saved = _viewModel.Display.Store.Save();
            _viewModel.StatusText = saved
                ? $"Display preset '{preset.Name}': hotkey {hotkey} saved" + (_hotkeyService == null ? " (turn on global hotkeys in Settings to use it)" : "")
                : _viewModel.Display.Store.LastError ?? "Could not save display presets.";
            return saved;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_HOTKEY = 0x0312;
            if (msg == WM_HOTKEY)
            {
                int hotkeyId = wParam.ToInt32();
                _hotkeyService?.HandleHotkeyMessage(hotkeyId);
                handled = true;
            }
            return IntPtr.Zero;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string propertyName) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName)); }
    }
}
