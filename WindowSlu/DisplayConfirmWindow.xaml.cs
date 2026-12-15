using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using WindowSlu.Services;

namespace WindowSlu
{
    /// <summary>
    /// Asks to keep new display settings, like Windows' own "Keep these display settings?" prompt.
    /// No answer before the countdown ends, closing the window or Escape all mean Revert.
    /// </summary>
    public partial class DisplayConfirmWindow : Window
    {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);
        private readonly DispatcherTimer _timer;
        private readonly string _presetName;

        public DisplayConfirmWindow(string presetName, TimeSpan timeout)
        {
            InitializeComponent();
            _presetName = presetName;
            SecondsLeft = Math.Max(1, (int)Math.Ceiling(timeout.TotalSeconds));
            TitleText.Text = $"Keep the display settings of '{presetName}'?";
            UpdateText();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) =>
            {
                SecondsLeft--;
                if (SecondsLeft <= 0) Decide(false, timedOut: true);
                else UpdateText();
            };
            Loaded += (s, e) => { _timer.Start(); Activate(); KeepButton.Focus(); };
            Closing += OnClosing;
        }

        public int SecondsLeft { get; private set; }
        /// <summary>Null while waiting; true to keep, false to revert.</summary>
        public bool? Kept { get; private set; }
        public bool TimedOut { get; private set; }

        /// <summary>Raised once with the decision (true = keep).</summary>
        public event EventHandler<bool>? Decided;

        public void Keep() => Decide(true, timedOut: false);
        public void Revert() => Decide(false, timedOut: false);
        /// <summary>Ends the countdown now (the same as waiting it out).</summary>
        public void Expire() => Decide(false, timedOut: true);

        private void UpdateText() =>
            CountdownText.Text = $"Reverting to the previous settings in {SecondsLeft} s.";

        private void KeepButton_Click(object sender, RoutedEventArgs e) => Keep();
        private void RevertButton_Click(object sender, RoutedEventArgs e) => Revert();

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            if (Kept == null) Decide(false, timedOut: false, closing: true);
        }

        private void Decide(bool keep, bool timedOut, bool closing = false)
        {
            if (Kept != null) return;
            Kept = keep;
            TimedOut = timedOut;
            _timer.Stop();
            LoggingService.LogInfo($"Display preset '{_presetName}': {(keep ? "kept" : timedOut ? "reverted after the countdown" : "reverted")}.");
            Decided?.Invoke(this, keep);
            if (!closing) Close();
        }
    }
}
