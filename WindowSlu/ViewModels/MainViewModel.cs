using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using WindowSlu.Models;
using WindowSlu.Services;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Generic;
using System;
using System.Windows;
using System.Windows.Data;

namespace WindowSlu.ViewModels
{
    public class MainViewModel : INotifyPropertyChanged
    {
        private readonly SettingsService _settingsService;
        public WindowService WindowService { get; }
        public GroupingService GroupingService { get; }
        public PresetService PresetService { get; }
        public LinkedDragService LinkedDragService { get; }
        public LayoutService LayoutService { get; }
        public SplitArrangementService SplitArrangementService { get; }
        public SettingsService SettingsService => _settingsService;
        private readonly MainWindow _mainWindow;
        private readonly DispatcherTimer _updateTimer;

        /// <summary>Per-window details of the latest result. Setting <see cref="StatusText"/> clears it, so set it afterwards.</summary>
        public string OperationDetails { get => _operationDetails; set { _operationDetails = value ?? string.Empty; OnPropertyChanged(); ScheduleReport(); } }
        private string _operationDetails = string.Empty;
        private bool _refreshing;

        private string _statusText = "Ready";
        /// <summary>The latest result. Every assignment (even of the same text) is one report for the toast and history.</summary>
        public string StatusText
        {
            get => _statusText;
            set
            {
                if (_statusText != value)
                {
                    _statusText = value;
                    OnPropertyChanged();
                }
                if (_operationDetails.Length > 0) { _operationDetails = string.Empty; OnPropertyChanged(nameof(OperationDetails)); }
                ScheduleReport();
            }
        }

        public OperationHistory History { get; } = new OperationHistory();
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer _toastTimer;
        private bool _reportScheduled, _suppressReport;
        private Action? _pendingUndo;

        /// <summary>Offers an undo action on the toast and history entry of the result reported in this turn.</summary>
        public void OfferUndo(Action undo) { _pendingUndo = undo; ScheduleReport(); }

        // A handler usually sets StatusText and then OperationDetails: report once, after the handler finished.
        private void ScheduleReport()
        {
            if (_suppressReport || _reportScheduled) return;
            _reportScheduled = true;
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(CommitReport));
        }

        /// <summary>Records the pending result now (normally done by the dispatcher right after the handler).</summary>
        public void CommitReport()
        {
            _reportScheduled = false;
            var undo = _pendingUndo; _pendingUndo = null;
            if (StatusText == "Ready" && undo == null) return;
            History.Report(StatusText, OperationDetails, undo);
        }

        private void SetHint(string text) { _suppressReport = true; try { StatusText = text; OperationDetails = string.Empty; } finally { _suppressReport = false; } }

        private void HistoryChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(OperationHistory.Toast)) return;
            _toastTimer.Stop();
            if (History.Toast != null) { _toastTimer.Interval = OperationHistory.ToastDuration(History.Toast); _toastTimer.Start(); }
        }

        /// <summary>Which inspector panel is shown: "Window", "Group" or "None" (the empty-state guide).</summary>
        public string InspectorMode => SelectedWindow != null ? "Window" : SelectedGroup != null ? "Group" : "None";
        public string InspectorTitle => SelectedWindow != null ? $"Window: {SelectedWindow.Title}"
            : SelectedGroup != null ? $"Group: {SelectedGroup.Name} ({SelectedGroup.Windows.Count})" : "Inspector";
        public bool IsSearching => !string.IsNullOrWhiteSpace(WindowFilterText);
        public string SearchResultSummary
        {
            get
            {
                int count = _filteredWindows.Count;
                return count == 0 ? "No matching windows." : $"{count} match{(count == 1 ? "" : "es")} · Enter to select";
            }
        }

        private WindowGroup? _selectedGroup;
        public WindowGroup? SelectedGroup
        {
            get => _selectedGroup;
            set
            {
                if (_selectedGroup != value)
                {
                    _selectedGroup = value;
                    OnPropertyChanged();
                    NotifyInspectorChanged();
                    NotifySplitTargetChanged();
                }
            }
        }

        private WindowInfo? _selectedWindow;
        public WindowInfo? SelectedWindow
        {
            get => _selectedWindow;
            set
            {
                if (_selectedWindow != value)
                {
                    _selectedWindow = value;
                    OnPropertyChanged();
                    NotifyInspectorChanged();
                    NotifySplitTargetChanged();
                }
            }
        }

        /// <summary>
        /// フラットなウィンドウリスト（後方互換性のため維持）
        /// </summary>
        public ObservableCollection<WindowInfo> Windows { get; } = new ObservableCollection<WindowInfo>();

        private string _windowFilterText = string.Empty;
        /// <summary>
        /// ウィンドウフィルタ用のテキスト
        /// </summary>
        public string WindowFilterText
        {
            get => _windowFilterText;
            set
            {
                if (_windowFilterText != value)
                {
                    _windowFilterText = value;
                    OnPropertyChanged();
                    _filteredWindows.Refresh();
                    OnPropertyChanged(nameof(IsSearching));
                    NotifyOperationTargetsChanged();
                    OnPropertyChanged(nameof(SearchResultSummary));
                }
            }
        }

        /// <summary>
        /// Search results over <see cref="Windows"/>. One stable view (not a new sequence per refresh), so the
        /// selected result and the inspector target survive the periodic window refresh.
        /// </summary>
        public ICollectionView FilteredWindows => _filteredWindows;
        private readonly ListCollectionView _filteredWindows;

        public bool MatchesFilter(WindowInfo window)
        {
            if (string.IsNullOrWhiteSpace(WindowFilterText)) return true;
            return (window.Title?.Contains(WindowFilterText.Trim(), StringComparison.OrdinalIgnoreCase) ?? false)
                || (window.ProcessName?.Contains(WindowFilterText.Trim(), StringComparison.OrdinalIgnoreCase) ?? false);
        }

        /// <summary>
        /// グループ化されたウィンドウリスト
        /// </summary>
        public ObservableCollection<WindowGroup> WindowGroups => GroupingService.Groups;

        public IReadOnlyList<WindowInfo> GetSplitTargets()
        {
            if (SelectedGroup != null) return SelectedGroup.Windows.ToList();
            if (SelectedWindow == null) return Array.Empty<WindowInfo>();
            var group = WindowGroups.FirstOrDefault(g => g.Windows.Any(w => w.Handle == SelectedWindow.Handle));
            return group?.Windows.ToList() ?? new List<WindowInfo> { SelectedWindow };
        }

        public bool CanSplitSelectedGroup => GetSplitTargets().Where(w => w.Handle != IntPtr.Zero).Select(w => w.Handle).Distinct().Count() >= 2;
        public string SplitTargetDescription => CanSplitSelectedGroup
            ? $"Arrange {GetSplitTargets().Count} windows on the first window's monitor."
            : "Select a group with at least two windows, or a window belonging to that group.";

        private void NotifyInspectorChanged()
        {
            OnPropertyChanged(nameof(InspectorMode));
            OnPropertyChanged(nameof(InspectorTitle));
        }

        public void NotifySplitTargetChanged()
        {
            NotifyOperationTargetsChanged();
            OnPropertyChanged(nameof(CanSplitSelectedGroup));
            OnPropertyChanged(nameof(SplitTargetDescription));
        }

        private bool _applyToAllWindows;
        public bool ApplyToAllWindows
        {
            get => _applyToAllWindows;
            set { _applyToAllWindows = value; OnPropertyChanged(); NotifyOperationTargetsChanged(); }
        }
        public IReadOnlyList<WindowInfo> GetOpacityTargets() => ApplyToAllWindows ? Windows.ToList()
            : SelectedWindow != null ? new[] { SelectedWindow }
            : SelectedGroup != null ? SelectedGroup.Windows.ToList() : Array.Empty<WindowInfo>();
        public string SelectionDescription => SelectedWindow != null ? $"Window '{SelectedWindow.Title}' (1)"
            : SelectedGroup != null ? $"Group '{SelectedGroup.Name}' ({SelectedGroup.Windows.Count})" : "No selection";
        private string SearchScope => IsSearching ? " · Includes windows hidden by search" : "";
        public string OpacityTargetDescription => ApplyToAllWindows ? $"All managed windows ({Windows.Count}){SearchScope}" : SelectionDescription;
        public string ResetAllDescription => $"Reset all managed windows ({Windows.Count}) to 100%{SearchScope}";
        public bool CanApplyOpacity => GetOpacityTargets().Count > 0;
        private WindowPreset? _selectedPreset;
        public WindowPreset? SelectedPreset
        {
            get => _selectedPreset;
            set
            {
                if (_selectedPreset != null) _selectedPreset.PropertyChanged -= PresetChanged;
                _selectedPreset = value;
                if (value != null) value.PropertyChanged += PresetChanged;
                OnPropertyChanged(); NotifyOperationTargetsChanged();
                // A selection hint, not an operation result: no toast or history entry.
                SetHint(value == null ? "Select a preset to apply." : "Preset selected. Check targets before Apply.");
            }
        }
        private void PresetChanged(object? sender, PropertyChangedEventArgs e) => NotifyOperationTargetsChanged();
        public string PresetTargetDescription
        {
            get
            {
                if (SelectedPreset == null) return "Select a preset to see targets and conditions.";
                var candidates = SelectedWindow != null ? new[] { SelectedWindow }
                    : SelectedGroup != null ? SelectedGroup.Windows.AsEnumerable() : WindowGroups.SelectMany(g => g.Windows);
                int count = candidates.Where(w => PresetService.MatchesTargetFilter(SelectedPreset, w)).Select(w => w.Handle).Distinct().Count();
                string group = string.IsNullOrWhiteSpace(SelectedPreset.TargetGroupId) ? "any group"
                    : WindowGroups.FirstOrDefault(g => g.Id == SelectedPreset.TargetGroupId)?.Name ?? SelectedPreset.TargetGroupId;
                return $"{(SelectedWindow == null && SelectedGroup == null ? "All managed windows" + SearchScope : SelectionDescription)}; process: {(string.IsNullOrWhiteSpace(SelectedPreset.TargetProcessName) ? "any" : SelectedPreset.TargetProcessName)}; group: {group}; matches: {count}";
            }
        }
        public void NotifyOperationTargetsChanged()
        {
            OnPropertyChanged(nameof(OpacityTargetDescription)); OnPropertyChanged(nameof(CanApplyOpacity));
            OnPropertyChanged(nameof(PresetTargetDescription)); OnPropertyChanged(nameof(ResetAllDescription));
        }
        public bool IsReadingWindowState { get; private set; }

        public int BulkOpacityPercent
        {
            get => _settingsService.Settings.BulkOpacityPercent;
            set
            {
                if (_settingsService.Settings.BulkOpacityPercent != value)
                {
                    _settingsService.Settings.BulkOpacityPercent = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>Display tab: displays, display presets and their editor.</summary>
        public DisplayViewModel Display { get; }

        public MainViewModel(SettingsService settingsService, WindowService windowService, MainWindow mainWindow, string? dataDirectory = null, bool enableSystemHooks = true,
            IDisplayPlatform? displayPlatform = null)
        {
            // An isolated host never reads or changes the real displays unless a test supplies its own platform.
            Display = new DisplayViewModel(displayPlatform ?? (enableSystemHooks ? new WindowsDisplayPlatform() : new NullDisplayPlatform()), dataDirectory);
            _settingsService = settingsService;
            WindowService = windowService;
            GroupingService = new GroupingService();
            PresetService = new PresetService(windowService, GroupingService, dataDirectory == null ? null : System.IO.Path.Combine(dataDirectory, "presets.json"));
            LinkedDragService = new LinkedDragService(GroupingService, windowService, enableHook: enableSystemHooks);
            LayoutService = new LayoutService(windowService, dataDirectory == null ? null : System.IO.Path.Combine(dataDirectory, "layouts.json"));
            SplitArrangementService = new SplitArrangementService(windowService);
            _mainWindow = mainWindow;
            _enableSystemHooks = enableSystemHooks;

            _updateTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2)
            };
            _updateTimer.Tick += async (s, e) => await RefreshWindowList();
            _filteredWindows = new ListCollectionView(Windows) { Filter = item => item is WindowInfo window && MatchesFilter(window) };
            _toastTimer = new DispatcherTimer();
            _toastTimer.Tick += (s, e) => { _toastTimer.Stop(); History.DismissToast(); };
            History.PropertyChanged += HistoryChanged;
            Windows.CollectionChanged += WindowsCollectionChanged;
        }

        // --- Click-through warning: windows that ignore the mouse look frozen, so the list always says so. ---
        public int ClickThroughCount => Windows.Count(w => w.IsClickThrough);
        public bool HasClickThroughWindows => ClickThroughCount > 0;
        public string ClickThroughWarning
        {
            get
            {
                var titles = Windows.Where(w => w.IsClickThrough).Select(w => $"'{(w.Title.Length > 46 ? w.Title[..45] + "…" : w.Title)}'").ToList();
                if (titles.Count == 0) return string.Empty;
                string names = titles.Count <= 2 ? string.Join(", ", titles) : $"{titles[0]}, {titles[1]} and {titles.Count - 2} more";
                return titles.Count == 1
                    ? $"⚠ 1 window ignores mouse clicks (click-through): {names}."
                    : $"⚠ {titles.Count} windows ignore mouse clicks (click-through): {names}.";
            }
        }

        private void WindowsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null) foreach (WindowInfo w in e.OldItems) w.PropertyChanged -= WindowStateChanged;
            if (e.NewItems != null) foreach (WindowInfo w in e.NewItems) w.PropertyChanged += WindowStateChanged;
            NotifyClickThroughChanged();
        }

        private void WindowStateChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(WindowInfo.IsClickThrough) || (e.PropertyName == nameof(WindowInfo.Title) && sender is WindowInfo { IsClickThrough: true }))
                NotifyClickThroughChanged();
        }

        private void NotifyClickThroughChanged()
        {
            OnPropertyChanged(nameof(ClickThroughCount));
            OnPropertyChanged(nameof(HasClickThroughWindows));
            OnPropertyChanged(nameof(ClickThroughWarning));
        }

        private readonly bool _enableSystemHooks;
        private bool _refreshRequested;

        /// <summary>Polling interval while window events drive the refresh: only a safety net for missed events.</summary>
        public static readonly TimeSpan FallbackPollingInterval = TimeSpan.FromSeconds(8);
        public static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(2);
        public WindowEventWatcher? EventWatcher { get; private set; }
        public TimeSpan CurrentPollingInterval => _updateTimer.Interval;

        public void Start()
        {
            // An isolated host never installs system hooks; it keeps the plain polling.
            if (_enableSystemHooks)
            {
                EventWatcher = new WindowEventWatcher(() => _ = RefreshWindowList(), _dispatcher)
                {
                    IsKnown = handle => Windows.Any(w => w.Handle == handle)
                };
                if (!EventWatcher.Start()) EventWatcher = null;
            }
            _updateTimer.Interval = EventWatcher != null ? FallbackPollingInterval : PollingInterval;
            _updateTimer.Start();
        }

        public void Stop()
        {
            _updateTimer.Stop();
            EventWatcher?.Dispose();
            LinkedDragService?.Dispose();
        }

        public async Task RefreshWindowList()
        {
            // A request during a running refresh is not dropped: one more refresh follows it.
            if (_refreshing) { _refreshRequested = true; return; }
            _refreshing = true;
            _refreshRequested = false;
            try
            {
                var newWindows = await Task.Run(() => WindowService.GetAllWindows());
                var foregroundWindow = await Task.Run(() => WindowService.GetForegroundWindow());

                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    IsReadingWindowState = true;
                    try
                    {
                        var newHandles = new HashSet<IntPtr>(newWindows.Select(w => w.Handle));
                        bool filterChanged = false;

                        foreach (var window in newWindows)
                        {
                            var existing = Windows.FirstOrDefault(w => w.Handle == window.Handle);
                            if (existing != null && existing.ProcessId != window.ProcessId)
                            {
                                if (SelectedWindow == existing) SelectedWindow = null;
                                Windows.Remove(existing);
                                existing = null;
                            }
                            if (existing == null)
                            {
                                window.Opacity = WindowService.GetTransparency(window.Handle);
                                window.IsTopMost = WindowService.IsTopMost(window.Handle);
                                window.IsClickThrough = WindowService.IsClickThrough(window.Handle);
                                WindowService.UpdateWindowPositionInfo(window);
                                Windows.Add(window);
                            }
                            else
                            {
                                bool matched = MatchesFilter(existing);
                                existing.Title = window.Title;
                                filterChanged |= matched != MatchesFilter(existing);
                                existing.Opacity = WindowService.GetTransparency(window.Handle);
                                bool isActuallyTopMost = WindowService.IsTopMost(window.Handle);
                                if (existing.IsTopMost != isActuallyTopMost)
                                {
                                    existing.IsTopMost = isActuallyTopMost;
                                }

                                bool isActuallyClickThrough = WindowService.IsClickThrough(window.Handle);
                                if (existing.IsClickThrough != isActuallyClickThrough)
                                {
                                    existing.IsClickThrough = isActuallyClickThrough;
                                }

                                // 位置情報を更新
                                WindowService.UpdateWindowPositionInfo(existing);
                            }
                        }

                        var windowsToRemove = Windows.Where(w => !newHandles.Contains(w.Handle)).ToList();
                        foreach (var window in windowsToRemove)
                        {
                            Windows.Remove(window);
                        }

                        if (SelectedWindow != null && !newHandles.Contains(SelectedWindow.Handle)) SelectedWindow = null;

                        // アクティブウィンドウを設定
                        foreach (var window in Windows)
                        {
                            window.IsActive = window.Handle == foregroundWindow;
                        }

                        // グループ化を更新
                        GroupingService.UpdateGroups(Windows);
                        OnPropertyChanged(nameof(WindowGroups));
                        if (filterChanged) _filteredWindows.Refresh();
                        OnPropertyChanged(nameof(SearchResultSummary));
                        NotifyInspectorChanged();
                        NotifySplitTargetChanged();
                    }
                    finally { IsReadingWindowState = false; }
                });
            }
            finally { _refreshing = false; }
            if (_refreshRequested) await RefreshWindowList();
        }

        /// <summary>
        /// 初回のグループ化を実行
        /// </summary>
        public void InitializeGroups()
        {
            GroupingService.GroupByProcess(Windows);
            OnPropertyChanged(nameof(WindowGroups));
        }

        public void UpdateWindowOpacity(int newOpacity)
        {
            // This is a placeholder.
            // The original implementation likely called _mainWindow.ShowTransparencyIndicator(newOpacity);
            _mainWindow.ShowTransparencyIndicator(newOpacity);
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
