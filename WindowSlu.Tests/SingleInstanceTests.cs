using WindowSlu.Services;

namespace WindowSlu.Tests;

// Uses a unique name per test: never the real "Local\WindowSlu.SingleInstance" of a running WindowSlu.
public class SingleInstanceTests
{
    private static string UniqueName() => @"Local\WindowSlu.Tests." + Guid.NewGuid().ToString("N");

    /// <summary>A Mutex can be entered again by its owner thread; another launch is another process, so ask from another thread.</summary>
    private static bool AcquireFromAnotherThread(string name)
    {
        bool acquired = false;
        var thread = new Thread(() =>
        {
            using var other = SingleInstanceService.TryAcquire(name);
            acquired = other != null;
        });
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        return acquired;
    }

    [Fact]
    public void SecondCopyDoesNotGetTheInstanceUntilTheFirstEnds()
    {
        string name = UniqueName();
        var first = SingleInstanceService.TryAcquire(name);
        Assert.NotNull(first);
        Assert.False(AcquireFromAnotherThread(name));
        first!.Dispose();
        Assert.True(AcquireFromAnotherThread(name));
    }

    [Fact]
    public void ShowAndExitRequestsReachTheRunningCopy()
    {
        string name = UniqueName();
        Assert.False(SingleInstanceService.SignalShow(name)); // nothing running yet
        Assert.False(SingleInstanceService.SignalExit(name));
        using var running = SingleInstanceService.TryAcquire(name)!;
        using var shown = new ManualResetEventSlim(false);
        using var exited = new ManualResetEventSlim(false);
        running.ShowRequested += shown.Set;
        running.ExitRequested += exited.Set;

        Assert.True(SingleInstanceService.SignalShow(name));
        Assert.True(shown.Wait(TimeSpan.FromSeconds(10)));
        Assert.False(exited.IsSet);

        Assert.True(SingleInstanceService.SignalExit(name));
        Assert.True(exited.Wait(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void RequestsStopAfterTheCopyEnds()
    {
        string name = UniqueName();
        var running = SingleInstanceService.TryAcquire(name)!;
        running.Dispose();
        running.Dispose(); // twice is harmless
        Assert.False(SingleInstanceService.SignalShow(name));
        Assert.False(SingleInstanceService.SignalExit(name));
    }
}
