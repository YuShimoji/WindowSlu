using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using WindowSlu.Models;

namespace WindowSlu.ViewModels
{
    /// <summary>
    /// Recent operation results: the newest is shown as a toast, the last <see cref="Capacity"/> stay in the history panel.
    /// Repeated reports of the same kind within <see cref="MergeWindow"/> (slider steps, mouse wheel ticks) update one record.
    /// </summary>
    public sealed class OperationHistory : INotifyPropertyChanged
    {
        public const int Capacity = 30;
        public static readonly TimeSpan MergeWindow = TimeSpan.FromSeconds(2);
        public static readonly TimeSpan ShortToast = TimeSpan.FromSeconds(4);
        public static readonly TimeSpan LongToast = TimeSpan.FromSeconds(10);

        private readonly Func<DateTime> _clock;
        private OperationRecord? _toast;
        private bool _isPanelOpen;

        public OperationHistory(Func<DateTime>? clock = null) { _clock = clock ?? (() => DateTime.Now); }

        public ObservableCollection<OperationRecord> Records { get; } = new();
        public OperationRecord? Latest => Records.FirstOrDefault();
        public int Count => Records.Count;
        public string ButtonText => $"History ({Records.Count})";

        /// <summary>The record currently shown as a toast; null when no toast is shown.</summary>
        public OperationRecord? Toast { get => _toast; private set { _toast = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsToastVisible)); } }
        public bool IsToastVisible => Toast != null;
        public bool IsPanelOpen { get => _isPanelOpen; set { _isPanelOpen = value; OnPropertyChanged(); } }

        /// <summary>Failures and undoable results stay longer so there is time to open the details or undo.</summary>
        public static TimeSpan ToastDuration(OperationRecord record) => record.IsFailure || record.CanUndo ? LongToast : ShortToast;

        public OperationRecord? Report(string message, string details = "", Action? undo = null)
        {
            if (string.IsNullOrWhiteSpace(message)) return null;
            details ??= string.Empty;
            var now = _clock();
            var latest = Latest;
            if (latest != null && undo == null && !latest.CanUndo && details.Length == 0 && !latest.HasDetails
                && now - latest.Time <= MergeWindow && OperationRecord.KindOf(latest.Message) == OperationRecord.KindOf(message))
            {
                latest.Update(message, details, now, null);
                Toast = latest;
                return latest;
            }
            var record = new OperationRecord(message, details, now, undo);
            Records.Insert(0, record);
            while (Records.Count > Capacity) Records.RemoveAt(Records.Count - 1);
            OnPropertyChanged(nameof(Latest)); OnPropertyChanged(nameof(Count)); OnPropertyChanged(nameof(ButtonText));
            Toast = record;
            return record;
        }

        public void DismissToast() => Toast = null;

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
