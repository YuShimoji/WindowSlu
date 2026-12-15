using System;
using System.Threading;

namespace WindowSlu.Services
{
    /// <summary>
    /// One WindowSlu per Windows session. Two copies would fight over the same global hotkeys (Win32 1409) and tray.
    /// A second launch asks the running copy to show itself; <c>WindowSlu.exe --exit</c> asks it to exit (used by the installer).
    /// </summary>
    public sealed class SingleInstanceService : IDisposable
    {
        public const string DefaultName = @"Local\WindowSlu.SingleInstance";

        private readonly Mutex _mutex;
        private readonly EventWaitHandle _showEvent;
        private readonly EventWaitHandle _exitEvent;
        private readonly RegisteredWaitHandle _showWait;
        private readonly RegisteredWaitHandle _exitWait;
        private bool _disposed;

        private SingleInstanceService(Mutex mutex, string name)
        {
            _mutex = mutex;
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName(name));
            _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName(name));
            _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => ShowRequested?.Invoke(), null, Timeout.Infinite, false);
            _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitEvent, (_, _) => ExitRequested?.Invoke(), null, Timeout.Infinite, false);
        }

        /// <summary>Raised on a thread-pool thread when another launch asks this copy to show its window.</summary>
        public event Action? ShowRequested;
        /// <summary>Raised on a thread-pool thread when <c>--exit</c> asks this copy to exit.</summary>
        public event Action? ExitRequested;

        /// <summary>The first copy gets the instance; later copies get null.</summary>
        public static SingleInstanceService? TryAcquire(string name = DefaultName)
        {
            var mutex = new Mutex(false, name);
            bool owned;
            try { owned = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { owned = true; } // the previous copy crashed: this one takes over
            if (!owned) { mutex.Dispose(); return null; }
            return new SingleInstanceService(mutex, name);
        }

        /// <summary>Asks the running copy to show its window. False when no copy that understands the request is running.</summary>
        public static bool SignalShow(string name = DefaultName) => Signal(ShowEventName(name));

        /// <summary>Asks the running copy to exit normally (it saves its settings). False when no such copy is running.</summary>
        public static bool SignalExit(string name = DefaultName) => Signal(ExitEventName(name));

        private static bool Signal(string eventName)
        {
            if (!EventWaitHandle.TryOpenExisting(eventName, out var handle)) return false;
            using (handle) return handle.Set();
        }

        private static string ShowEventName(string name) => name + ".Show";
        private static string ExitEventName(string name) => name + ".Exit";

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _showWait.Unregister(null);
            _exitWait.Unregister(null);
            _showEvent.Dispose();
            _exitEvent.Dispose();
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { } // released from another thread: the handle still closes
            _mutex.Dispose();
        }
    }
}
