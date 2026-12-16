using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace WindowSlu.Models
{
    /// <summary>
    /// ウィンドウグループを表すモデルクラス
    /// </summary>
    public class WindowGroup : INotifyPropertyChanged
    {
        private string _id = string.Empty;
        private string _name = string.Empty;
        private GroupType _type = GroupType.AutoByProcess;
        private string? _processNameFilter;
        private bool _isExpanded = true;
        private ImageSource? _groupIcon;
        private bool _isSelected;
        private bool _linkedDragEnabled = false;

        /// <summary>
        /// グループの一意識別子
        /// </summary>
        public string Id
        {
            get => _id;
            set => SetField(ref _id, value);
        }

        /// <summary>
        /// グループの表示名
        /// </summary>
        public string Name
        {
            get => _name;
            set => SetField(ref _name, value);
        }

        /// <summary>
        /// グループの種類（自動/手動）
        /// </summary>
        public GroupType Type
        {
            get => _type;
            set => SetField(ref _type, value);
        }

        /// <summary>
        /// 自動グループの場合のプロセス名フィルタ
        /// </summary>
        public string? ProcessNameFilter
        {
            get => _processNameFilter;
            set => SetField(ref _processNameFilter, value);
        }

        /// <summary>
        /// グループに属するウィンドウのコレクション
        /// </summary>
        public ObservableCollection<WindowInfo> Windows { get; } = new ObservableCollection<WindowInfo>();

        /// <summary>
        /// TreeViewでの展開状態
        /// </summary>
        public bool IsExpanded
        {
            get => _isExpanded;
            set => SetField(ref _isExpanded, value);
        }

        /// <summary>
        /// グループのアイコン（先頭ウィンドウから取得）
        /// </summary>
        public ImageSource? GroupIcon
        {
            get => _groupIcon;
            set => SetField(ref _groupIcon, value);
        }

        /// <summary>
        /// グループが選択されているかどうか
        /// </summary>
        public bool IsSelected
        {
            get => _isSelected;
            set => SetField(ref _isSelected, value);
        }

        /// <summary>
        /// このグループで連動ドラッグを有効にするかどうか
        /// </summary>
        public bool LinkedDragEnabled
        {
            get => _linkedDragEnabled;
            set => SetField(ref _linkedDragEnabled, value);
        }

        /// <summary>
        /// グループ内のウィンドウ数を取得
        /// </summary>
        public int WindowCount => Windows.Count;
        public bool IsSingleAppWindow => Type == GroupType.AutoByProcess && Windows.Count == 1;

        /// <summary>
        /// 表示用のグループヘッダーテキスト
        /// </summary>
        public string DisplayHeader => $"{Name} ({WindowCount} windows)";

        private int _opacityTarget = 100;
        public int OpacityTarget { get => _opacityTarget; set => SetField(ref _opacityTarget, value); }
        public string OpacitySummary => Windows.Count == 0 ? "Actual: no windows"
            : Windows.Select(w => w.Opacity).Distinct().Count() == 1 ? $"Actual: {Windows[0].Opacity}% ({Windows.Count} windows)"
            : $"Actual: mixed {Windows.Min(w => w.Opacity)}–{Windows.Max(w => w.Opacity)}% ({Windows.Count} windows)";
        /// <summary>Compact actual opacity for the group header, e.g. "70%" or "25–100%".</summary>
        public string OpacityBadge => Windows.Count == 0 ? "–"
            : Windows.Select(w => w.Opacity).Distinct().Count() == 1 ? $"{Windows[0].Opacity}%"
            : $"{Windows.Min(w => w.Opacity)}–{Windows.Max(w => w.Opacity)}%";
        // Size inputs start from the first window's actual size and follow it until the user types a value.
        private string _sizeWidthText = string.Empty;
        private string _sizeHeightText = string.Empty;
        private bool _sizeEdited;
        public string SizeWidthText { get => _sizeWidthText; set { if (SetField(ref _sizeWidthText, value ?? string.Empty)) _sizeEdited = true; } }
        public string SizeHeightText { get => _sizeHeightText; set { if (SetField(ref _sizeHeightText, value ?? string.Empty)) _sizeEdited = true; } }
        /// <summary>True while the inputs hold the user's own values rather than the actual size.</summary>
        public bool IsSizeEdited => _sizeEdited;
        public string SizeSummary => Windows.Count == 0 ? "Actual size: no windows"
            : Windows.Select(w => (w.Width, w.Height)).Distinct().Count() == 1 ? $"Actual size: {Windows[0].Width} × {Windows[0].Height} px"
            : $"Actual size: mixed {Windows.Min(w => w.Width)}–{Windows.Max(w => w.Width)} × {Windows.Min(w => w.Height)}–{Windows.Max(w => w.Height)} px; inputs start from '{Windows[0].Title}'";

        /// <summary>Shows the first window's actual size in the inputs. Without force, values the user typed are kept.</summary>
        public void SyncSizeInputs(bool force = false)
        {
            if (_sizeEdited && !force) return;
            SetField(ref _sizeWidthText, Windows.Count == 0 ? string.Empty : Windows[0].Width.ToString(), nameof(SizeWidthText));
            SetField(ref _sizeHeightText, Windows.Count == 0 ? string.Empty : Windows[0].Height.ToString(), nameof(SizeHeightText));
            _sizeEdited = false;
        }

        private static readonly string[] ObservedProperties = { nameof(WindowInfo.Opacity), nameof(WindowInfo.Width), nameof(WindowInfo.Height) };
        private readonly HashSet<WindowInfo> _observed = new();
        private void ObserveOpacity()
        {
            foreach (var old in _observed.Where(w => !Windows.Contains(w)).ToList())
            {
                foreach (var property in ObservedProperties) PropertyChangedEventManager.RemoveHandler(old, WindowChanged, property);
                _observed.Remove(old);
            }
            foreach (var window in Windows.Where(w => !_observed.Contains(w)))
            {
                foreach (var property in ObservedProperties) PropertyChangedEventManager.AddHandler(window, WindowChanged, property);
                _observed.Add(window);
            }
            OnPropertyChanged(nameof(OpacitySummary));
            OnPropertyChanged(nameof(OpacityBadge));
            OnPropertyChanged(nameof(SizeSummary));
            SyncSizeInputs();
        }
        private void WindowChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(WindowInfo.Opacity)) { OnPropertyChanged(nameof(OpacitySummary)); OnPropertyChanged(nameof(OpacityBadge)); return; }
            OnPropertyChanged(nameof(SizeSummary));
            SyncSizeInputs();
        }

        public WindowGroup()
        {
            _id = Guid.NewGuid().ToString();
            Windows.CollectionChanged += (s, e) =>
            {
                ObserveOpacity();
                OnPropertyChanged(nameof(WindowCount));
                OnPropertyChanged(nameof(IsSingleAppWindow));
                if (IsSingleAppWindow) IsExpanded = true;
                OnPropertyChanged(nameof(DisplayHeader));

                // 先頭ウィンドウからアイコンを取得
                if (Windows.Count > 0 && GroupIcon == null)
                {
                    GroupIcon = Windows[0].Icon;
                }
            };
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }
    }

    /// <summary>
    /// グループの種類
    /// </summary>
    public enum GroupType
    {
        /// <summary>
        /// プロセス名による自動グループ
        /// </summary>
        AutoByProcess,

        /// <summary>
        /// ユーザー定義の手動グループ
        /// </summary>
        Manual
    }
}
