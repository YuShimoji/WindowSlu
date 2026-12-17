using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WindowSlu.Models;
using WindowSlu.Services;

namespace WindowSlu;

public partial class MainWindow
{
    private const int PointerMenuId = 0x5301;
    private static readonly TimeSpan PointerHoldDelay = TimeSpan.FromMilliseconds(250);
    private bool _pointerRegistered;
    private WindowInfo? _pendingPointerTarget;
    private long _pointerPressedAt;
    private readonly DispatcherTimer _pointerTimer = new() { Interval = TimeSpan.FromMilliseconds(35) };

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private void PointerPreference_Click(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not CheckBox box) return;
        box.GetBindingExpression(CheckBox.IsCheckedProperty)?.UpdateSource();
        ConfigurePointerMenu();
        if (!_settingsService.SavePreferences()) PointerStatus.Text = _settingsService.LastError;
    }

    private void ReleasePointerShortcut()
    {
        ClosePointerMenu();
        if (_pointerRegistered) UnregisterHotKey(_hwnd, PointerMenuId);
        _pointerRegistered = false;
    }

    private void ConfigurePointerMenu()
    {
        if (!_enableSystemHooks) return;
        ReleasePointerShortcut();
        if (!_settingsService.Settings.PointerMenuEnabled)
        {
            PointerStatus.Text = "Off";
            return;
        }
        // MOD_NOREPEAT prevents retargeting while the shortcut is held.
        _pointerRegistered = RegisterHotKey(_hwnd, PointerMenuId, 0x4000 | 1 | 2, 'Q');
        PointerStatus.Text = !_pointerRegistered ? $"Ctrl+Alt+Q unavailable ({Marshal.GetLastWin32Error()})"
            : _settingsService.Settings.PointerMenuStaysOpen ? "Press once to open" : "Hold to open (0.25 s)";
        if (!_pointerRegistered) _viewModel.StatusText = PointerStatus.Text;
    }

    private static bool IsNativeKeyDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    private static bool PointerShortcutDown() => IsNativeKeyDown('Q') && IsNativeKeyDown(0x11) && IsNativeKeyDown(0x12);

    private void ShowPointerMenu(IntPtr handle, bool shortcutDown)
    {
        if (_exiting) return;
        bool keepOpen = _settingsService.Settings.PointerMenuStaysOpen;
        if (PointerMenu.IsOpen)
        {
            ClosePointerMenu();
            if (keepOpen) return;
        }
        if (keepOpen)
        {
            OpenPointerMenu(handle);
            return;
        }
        ClosePointerMenu();
        if (!shortcutDown) return;
        var target = _viewModel.Windows.FirstOrDefault(w => w.Handle == handle);
        if (target == null || !IsCurrent(target)) return;
        _pendingPointerTarget = target;
        _pointerPressedAt = Stopwatch.GetTimestamp();
        _pointerTimer.Start();
    }

    private void OpenPointerMenu(IntPtr handle)
    {
        var info = _viewModel.Windows.FirstOrDefault(w => w.Handle == handle);
        if (info == null || !IsCurrent(info))
        {
            _viewModel.StatusText = "No managed window under the pointer.";
            return;
        }

        info.Opacity = _viewModel.WindowService.GetTransparency(handle);
        info.IsTopMost = _viewModel.WindowService.IsTopMost(handle);
        info.IsClickThrough = _viewModel.WindowService.IsClickThrough(handle);
        PointerMenu.DataContext = info;
        PointerResult.Text = _settingsService.Settings.PointerMenuStaysOpen ? "Esc to close" : "Release to close";
        PointerMenu.IsOpen = true;
        _pointerTimer.Start();
    }

    private bool IsCurrent(WindowInfo info) =>
        _viewModel.Windows.Contains(info) && WindowService.StillOwnsHandle(info);

    private void CheckPointerMenu(object? sender, EventArgs e) =>
        UpdatePointerMenu(PointerShortcutDown(), IsNativeKeyDown(0x1B), Stopwatch.GetElapsedTime(_pointerPressedAt));

    private void UpdatePointerMenu(bool shortcutDown, bool escapeDown, TimeSpan heldFor)
    {
        if (escapeDown || (!_settingsService.Settings.PointerMenuStaysOpen && !shortcutDown))
        {
            ClosePointerMenu();
            return;
        }
        if (_pendingPointerTarget is { } pending)
        {
            if (!IsCurrent(pending)) ClosePointerMenu();
            else if (heldFor >= PointerHoldDelay)
            {
                _pendingPointerTarget = null;
                OpenPointerMenu(pending.Handle);
            }
            return;
        }
        if (PointerMenu.DataContext is not WindowInfo info || !IsCurrent(info))
            ClosePointerMenu();
    }

    private void PointerMenu_Closed(object? sender, EventArgs e) => ClosePointerMenu();

    private void ClosePointerMenu()
    {
        _pointerTimer.Stop();
        _pendingPointerTarget = null;
        PointerMenu.IsOpen = false;
        PointerMenu.ClearValue(DataContextProperty);
    }

    private void PointerOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider { DataContext: WindowInfo info } && PointerMenu?.IsOpen == true && IsCurrent(info))
            OpacitySlider_ValueChanged(sender, e);
    }

    private void PointerPin_Click(object sender, RoutedEventArgs e)
    {
        if (PointerMenu.DataContext is WindowInfo info && IsCurrent(info)) PinButton_Click(sender, e);
    }

    private void PointerThrough_Click(object sender, RoutedEventArgs e)
    {
        if (PointerMenu.DataContext is not WindowInfo info || !IsCurrent(info)) return;
        ClickThroughButton_Click(sender, e);
        PointerResult.Text = info.IsClickThrough ? RecoveryHint : "Clicks enabled";
    }

    private void Remember_Click(object sender, RoutedEventArgs e) => ChangePosition(sender, true);
    private void Restore_Click(object sender, RoutedEventArgs e) => ChangePosition(sender, false);

    private void ChangePosition(object sender, bool save)
    {
        void Report(string text)
        {
            _viewModel.StatusText = text;
            if (PointerMenu.IsOpen) PointerResult.Text = text;
        }
        if (sender is not FrameworkElement { DataContext: WindowInfo info } || !IsCurrent(info))
        {
            Report("Window no longer available.");
            return;
        }
        string? path;
        try
        {
            using var process = Process.GetProcessById(info.ProcessId);
            path = process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            path = null;
        }
        if (string.IsNullOrEmpty(path)) { Report("Cannot identify application."); return; }
        var positions = _settingsService.Settings.SavedPositions ??= new();
        var key = path.ToUpperInvariant();
        positions.TryGetValue(key, out var previous);
        if (save)
        {
            var entry = _viewModel.WindowService.CaptureBounds(info);
            if (entry == null) { Report("Restore the window to normal size before saving."); return; }
            positions[key] = entry;
            if (!_settingsService.SavePreferences())
            {
                if (previous == null) positions.Remove(key);
                else positions[key] = previous;
                Report(_settingsService.LastError ?? "Could not save position.");
                return;
            }
            Report($"Saved for {info.ProcessName} · {entry.Width} × {entry.Height}");
        }
        else if (previous == null) Report("No saved position for this app.");
        else Report(_viewModel.WindowService.RestoreBounds(info, previous)
            ? "Position and size restored." : "Could not restore the exact position and size.");
    }
}
