using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace WindowSlu.Models
{
    /// <summary>One reported operation result, shown as a toast and kept in the operation history.</summary>
    public sealed class OperationRecord : INotifyPropertyChanged
    {
        private static readonly Regex FailureCount = new(@"\b[1-9]\d* failed\b", RegexOptions.Compiled);
        private string _message = string.Empty;
        private string _details = string.Empty;
        private DateTime _time;
        private Action? _undo;

        public OperationRecord(string message, string details, DateTime time, Action? undo = null, string undoLabel = "Undo")
        {
            _time = time; _message = message; _details = details; _undo = undo; UndoLabel = undoLabel;
        }

        public DateTime Time { get => _time; private set { _time = value; OnPropertyChanged(); OnPropertyChanged(nameof(TimeText)); } }
        public string TimeText => Time.ToString("HH:mm:ss");
        public string Message { get => _message; private set { _message = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsFailure)); } }
        public string Details { get => _details; private set { _details = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasDetails)); } }
        public bool HasDetails => Details.Length > 0;
        public string UndoLabel { get; }
        public bool CanUndo => _undo != null;

        /// <summary>A result with failed windows, or a message that says the change did not happen.</summary>
        public bool IsFailure => IsFailureMessage(Message);

        public static bool IsFailureMessage(string message) =>
            FailureCount.IsMatch(message)
            || message.StartsWith("Could not", StringComparison.OrdinalIgnoreCase)
            || message.StartsWith("Failed", StringComparison.OrdinalIgnoreCase)
            || message.Contains("failed to", StringComparison.OrdinalIgnoreCase)
            || message.Contains("error", StringComparison.OrdinalIgnoreCase);

        /// <summary>Runs the offered undo once; the record no longer offers it afterwards.</summary>
        public bool RunUndo()
        {
            var undo = _undo;
            if (undo == null) return false;
            _undo = null;
            OnPropertyChanged(nameof(CanUndo));
            undo();
            return true;
        }

        /// <summary>Replaces this record with a newer report of the same kind (for example, repeated slider steps).</summary>
        internal void Update(string message, string details, DateTime time, Action? undo)
        {
            Message = message; Details = details; Time = time;
            if (undo != null) { _undo = undo; OnPropertyChanged(nameof(CanUndo)); }
        }

        /// <summary>The text before the first ':' identifies what was operated on, e.g. "'Editor' actual opacity".</summary>
        internal static string KindOf(string message)
        {
            int colon = message.IndexOf(':');
            return colon > 0 ? message[..colon] : message;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
