using WindowSlu.Models;
using WindowSlu.ViewModels;

namespace WindowSlu.Tests;

public class OperationHistoryTests
{
    private DateTime _now = new(2026, 12, 13, 10, 0, 0);
    private OperationHistory Create() => new(() => _now);

    [Fact]
    public void RepeatedReportsOfOneKindWithinTwoSecondsUpdateOneEntry()
    {
        var history = Create();
        history.Report("'Editor' actual opacity: 70%");
        _now = _now.AddSeconds(1);
        var merged = history.Report("'Editor' actual opacity: 60%");
        Assert.Single(history.Records);
        Assert.Equal("'Editor' actual opacity: 60%", merged!.Message);
        Assert.Same(merged, history.Toast);

        _now = _now.AddSeconds(3); // later: a new operation
        history.Report("'Editor' actual opacity: 50%");
        history.Report("'Viewer' actual opacity: 50%"); // another window: a different kind
        Assert.Equal(3, history.Count);
        Assert.Equal("History (3)", history.ButtonText);
    }

    [Fact]
    public void FailuresDetailsAndUndoAreNeverMergedAway()
    {
        var history = Create();
        history.Report("Group resize: 2 succeeded, 0 failed, 0 unmatched, 0 ambiguous");
        var failed = history.Report("Group resize: 1 succeeded, 1 failed, 0 unmatched, 0 ambiguous", "'Viewer': actual 640 x 480 px");
        Assert.Equal(2, history.Count);
        Assert.True(failed!.IsFailure); Assert.True(failed.HasDetails);
        Assert.False(history.Records[1].IsFailure);
        Assert.Equal(OperationHistory.LongToast, OperationHistory.ToastDuration(failed));
        Assert.Equal(OperationHistory.ShortToast, OperationHistory.ToastDuration(history.Records[1]));
    }

    [Theory]
    [InlineData("Opacity 80%: 3 succeeded, 0 failed, 0 unmatched, 0 ambiguous", false)]
    [InlineData("Opacity 80%: 2 succeeded, 1 failed, 0 unmatched, 0 ambiguous", true)]
    [InlineData("Could not resize 'Editor'; actual size: 800 x 600", true)]
    [InlineData("Failed to register hotkey Ctrl+F2.", true)]
    [InlineData("Created group 'Work'", false)]
    public void FailureIsRecognizedFromTheMessage(string message, bool failure) =>
        Assert.Equal(failure, OperationRecord.IsFailureMessage(message));

    [Fact]
    public void UndoRunsOnceAndKeepsAtMostCapacityEntries()
    {
        var history = Create();
        int undone = 0;
        var deleted = history.Report("Deleted preset 'A'. Undo is available below.", undo: () => undone++);
        Assert.True(deleted!.CanUndo);
        Assert.Equal(OperationHistory.LongToast, OperationHistory.ToastDuration(deleted));
        Assert.True(deleted.RunUndo()); Assert.False(deleted.RunUndo());
        Assert.Equal(1, undone); Assert.False(deleted.CanUndo);

        for (int i = 0; i < OperationHistory.Capacity + 5; i++) { _now = _now.AddSeconds(5); history.Report($"Operation {i}"); }
        Assert.Equal(OperationHistory.Capacity, history.Count);
        Assert.Equal($"Operation {OperationHistory.Capacity + 4}", history.Latest!.Message);
        history.DismissToast(); Assert.False(history.IsToastVisible);
        Assert.Null(history.Report("   "));
    }
}
