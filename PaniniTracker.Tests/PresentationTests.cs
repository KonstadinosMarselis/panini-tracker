using PaniniTracker.Core.Models;
using PaniniTracker.Web.Services;
using Xunit;

namespace PaniniTracker.Tests;

public class PresentationTests
{
    private static CollectionSummary Counts(int owned, int total) => new() { Owned = owned, Total = total };

    [Fact]
    public void FilteredEmptyTakesPrecedenceOverCompletionAndNoDuplicates()
    {
        foreach (var tab in new[] { "missing", "owned", "all", "extras", "duplicates" })
            Assert.Equal("Δεν βρέθηκαν αποτελέσματα", CollectionHint.For(tab, true, Counts(4, 4), Counts(2, 2)).Title);
    }

    [Fact]
    public void CustomCountsDistinguishBasicExtraAndFullCompletion()
    {
        Assert.Contains("βασική", CollectionHint.For("missing", false, Counts(3, 3), Counts(0, 1)).Title);
        Assert.Contains("Extra", CollectionHint.For("extras", false, Counts(1, 3), Counts(1, 1)).Title);
        Assert.Contains("ολόκληρη", CollectionHint.For("extras", false, Counts(3, 3), Counts(1, 1)).Title);
        Assert.Contains("βασική", CollectionHint.For("missing", false, Counts(3, 3), Counts(0, 0)).Title);
    }

    [Fact]
    public void NoListDoesNotMeanCompleteOrReadyForEntry()
    {
        foreach (var tab in new[] { "missing", "extras", "owned" })
            Assert.Equal("total", CollectionHint.For(tab, false, Counts(0, 0), Counts(0, 0)).Icon);
        Assert.Contains("Ξεκίνα", CollectionHint.For("owned", false, Counts(0, 1), null).Title);
        Assert.Contains("διπλά", CollectionHint.For("duplicates", false, Counts(1, 1), null).Title);
    }

    [Theory]
    [InlineData(0, 0, 0, "info")]
    [InlineData(8, 3, 0, "success")]
    [InlineData(0, 2, 0, "success")]
    [InlineData(8, 3, 2, "warning")]
    public void EntryUsesActualCounts(int added, int doubles, int unknown, string expected)
    {
        var (kind, text) = CollectionHint.Entry(new AddStickerResult { Added = added, Duplicates = doubles, Unknown = unknown });
        Assert.Equal(expected, kind);
        Assert.Contains($"Νέα αυτοκόλλητα: {added}", text);
        Assert.Contains($"Διπλά: {doubles}", text);
        Assert.EndsWith($"κωδικοί: {unknown}", text);
    }

    [Fact]
    public async Task RepeatsDependOnActionTimeEditingAndEditorInstance()
    {
        var guard = new QuickGuard();
        int calls = 0;
        Task Save(QuickAttempt a) { calls++; a.Saved = true; return Task.CompletedTask; }
        await guard.SubmitAsync("1", true, Save, 0);
        await guard.SubmitAsync("1", true, Save, 399);
        Assert.Equal(1, calls);
        await guard.SubmitAsync("1", true, Save, 400);
        await guard.SubmitAsync("1", false, Save, 401);
        guard.Edited();
        await guard.SubmitAsync("1", false, Save, 402);
        await new QuickGuard().SubmitAsync("1", false, Save, 403);
        Assert.Equal(5, calls);
    }

    [Fact]
    public async Task PendingSubmissionBlocksReentryButFailureAllowsImmediateRetry()
    {
        var guard = new QuickGuard();
        var pending = new TaskCompletionSource();
        var first = guard.SubmitAsync("1", true, _ => pending.Task, 0);
        Assert.True(guard.Busy);
        await guard.SubmitAsync("1", true, _ => throw new Exception(), 1);
        pending.SetResult();
        await first;
        await Assert.ThrowsAsync<IOException>(() => guard.SubmitAsync("1", true, _ => throw new IOException(), 2));
        Assert.False(guard.Busy);
        bool ran = false;
        await guard.SubmitAsync("1", true, a => { ran = a.Saved = true; return Task.CompletedTask; }, 3);
        Assert.True(ran);
    }
}
