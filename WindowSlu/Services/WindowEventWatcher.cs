using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace WindowSlu.Services
{
    /// <summary>
    /// Turns window creation, destruction, show/hide, title and foreground changes into window-list refreshes.
    /// Bursts are merged: a refresh runs <see cref="Delay"/> after the first event, and at most once per <see cref="MinInterval"/>.
    /// </summary>
    public sealed class WindowEventWatcher : IDisposable
    {
        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        public const uint EVENT_OBJECT_CREATE = 0x8000;
        public const uint EVENT_OBJECT_DESTROY = 0x8001;
        public const uint EVENT_OBJECT_SHOW = 0x8002;
        public const uint EVENT_OBJECT_HIDE = 0x8003;
        public const uint EVENT_OBJECT_NAMECHANGE = 0x800C;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
        private const int OBJID_WINDOW = 0;
        private const int CHILDID_SELF = 0;
        private const uint GA_ROOT = 2;

        private delegate void WinEventDelegate(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventDelegate proc, uint processId, uint threadId, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        private readonly Action _refresh;
        private readonly DispatcherTimer _timer;
        private readonly WinEventDelegate _callback; // kept alive while hooks exist
        private readonly List<IntPtr> _hooks = new();
        private DateTime _lastRefresh = DateTime.MinValue;

        public WindowEventWatcher(Action refresh, Dispatcher dispatcher)
        {
            _refresh = refresh;
            _callback = (_, type, hwnd, idObject, idChild, _, _) => OnEvent(type, hwnd, idObject, idChild);
            _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
            _timer.Tick += (_, _) => { _timer.Stop(); _lastRefresh = DateTime.UtcNow; RefreshCount++; _refresh(); };
        }

        public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(300);
        public TimeSpan MinInterval { get; set; } = TimeSpan.FromSeconds(1);
        /// <summary>Whether a top-level window event matters. Default: a root window (child controls are ignored).</summary>
        public Func<IntPtr, bool> IsRelevant { get; set; } = hwnd => GetAncestor(hwnd, GA_ROOT) == hwnd;
        /// <summary>Destroyed windows cannot be inspected any more: only those already listed matter.</summary>
        public Func<IntPtr, bool> IsKnown { get; set; } = _ => true;
        public int AcceptedEvents { get; private set; }
        public int RefreshCount { get; private set; }
        public bool IsRunning => _hooks.Count > 0;

        /// <param name="processId">0 for every process; a process id limits the hooks to it (tests).</param>
        /// <param name="skipOwnProcess">Ignore WindowSlu's own windows (tooltips, menus, dialogs).</param>
        public bool Start(uint processId = 0, bool skipOwnProcess = true)
        {
            if (IsRunning) return true;
            uint flags = WINEVENT_OUTOFCONTEXT | (skipOwnProcess ? WINEVENT_SKIPOWNPROCESS : 0);
            foreach (var (min, max) in new[] { (EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND), (EVENT_OBJECT_CREATE, EVENT_OBJECT_HIDE), (EVENT_OBJECT_NAMECHANGE, EVENT_OBJECT_NAMECHANGE) })
            {
                var hook = SetWinEventHook(min, max, IntPtr.Zero, _callback, processId, 0, flags);
                if (hook == IntPtr.Zero) { LoggingService.LogError($"WindowEventWatcher: SetWinEventHook 0x{min:X}-0x{max:X} failed; polling stays the only refresh."); Stop(); return false; }
                _hooks.Add(hook);
            }
            LoggingService.LogInfo("WindowEventWatcher: window events drive the list refresh.");
            return true;
        }

        public void Stop()
        {
            foreach (var hook in _hooks) UnhookWinEvent(hook);
            _hooks.Clear();
            _timer.Stop();
        }

        /// <summary>Filters one WinEvent and schedules a merged refresh. Called on the hooking (UI) thread.</summary>
        public void OnEvent(uint eventType, IntPtr hwnd, int idObject, int idChild)
        {
            if (hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != CHILDID_SELF) return;
            bool relevant = eventType switch
            {
                EVENT_SYSTEM_FOREGROUND => true,
                EVENT_OBJECT_DESTROY => IsKnown(hwnd),
                EVENT_OBJECT_CREATE or EVENT_OBJECT_SHOW or EVENT_OBJECT_HIDE or EVENT_OBJECT_NAMECHANGE => IsRelevant(hwnd),
                _ => false
            };
            if (!relevant) return;
            AcceptedEvents++;
            if (_timer.IsEnabled) return; // already scheduled: this event is included
            var wait = Delay;
            var sinceLast = DateTime.UtcNow - _lastRefresh;
            if (sinceLast + Delay < MinInterval) wait = MinInterval - sinceLast;
            _timer.Interval = wait;
            _timer.Start();
        }

        public void Dispose() => Stop();
    }
}
