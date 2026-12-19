using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using PaniniTracker.Web.Services;
using Xunit;

namespace PaniniTracker.Tests;

public class QuantityTests
{
    private static CollectionService Load(bool euro = false)
    {
        var c = new CollectionService(euro ? AlbumDefinition.EuroLeague : AlbumDefinition.Fifa);
        var file = euro ? "PANINI_EUROLEAGUE2026_2027_ALBUM_LIST.txt" : "PANINI_FIFA2026_ALBUM_LIST.txt";
        c.ImportAlbumList(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file)));
        return c;
    }

    [Fact]
    public void StepsUpdateOwnershipDuplicatesAndProgress()
    {
        var c = Load();
        foreach (var expected in new[] { 1, 2, 3, 2, 1, 0 })
        {
            Assert.True(c.ChangeQuantity("ARG1", expected > c.GetQuantity("ARG1") ? 1 : -1));
            Assert.Equal(expected, c.GetQuantity("ARG1"));
            Assert.Equal(Math.Max(0, expected - 1), c.GetTotalDuplicates());
            Assert.Equal(expected > 0 ? 1 : 0, c.GetSummary().Owned);
            Assert.Equal(expected > 0 ? 990 : 991, c.GetSummary().Missing);
            Assert.Equal(expected > 0, c.GetSummary().CompletionPercentage > 0);
            Assert.Equal(expected > 0 ? 1 : 0, c.GetGroupStats().Single(g => g.Group == "ARG").Owned);
        }
        Assert.Empty(c.DuplicateStickers);
    }

    [Theory]
    [InlineData("ARG1", -1)]
    [InlineData("ARG1", 2)]
    [InlineData("UNKNOWN", 1)]
    public void InvalidStepsDoNothing(string code, int step)
    {
        var c = Load();
        Assert.False(c.ChangeQuantity(code, step));
        Assert.Equal(0, c.GetQuantity(code));
    }

    [Theory]
    [InlineData("S233", "Rare")]
    [InlineData("SR233", "Super-Rare")]
    public void ExtrasStaySeparate(string code, string category)
    {
        var c = Load(true);
        var fifa = Load();
        Assert.Equal(508, c.GetAllRows("", "ΟΛΑ", "Σελίδα").Count);
        Assert.Equal(991, fifa.GetAllRows("", "ΟΛΑ", "Σελίδα").Count);
        Assert.True(c.ChangeQuantity(code, 1));
        Assert.True(c.ChangeQuantity(code, 1));
        Assert.False(fifa.ChangeQuantity(code, 1));
        Assert.Equal(0, fifa.GetTotalDuplicates());
        Assert.Equal(0, c.GetSummary().Owned);
        Assert.Equal(1, c.GetExtraSummary().Owned);
        Assert.Equal(1, c.GetCategorySummary(category).Owned);
        Assert.Null(Assert.Single(c.GetAllRows(code, "ΟΛΑ", "Σελίδα", category)).Page);
    }

    [Fact]
    public void LegacyLooseCopiesAreCountedOnlyOnce()
    {
        var c = Load();
        for (int i = 0; i < 3; i++) c.AddOwnedCodes("ARG1");
        c.RemoveOwnedCodes("ARG1");
        Assert.Contains("ARG1", c.OwnedStickers);
        Assert.Equal(1, c.GetTotalDuplicates());
        Assert.Equal(2, c.GetQuantity("ARG1"));
        c.ChangeQuantity("ARG1", -1);
        Assert.Contains("ARG1", c.OwnedStickers);
        Assert.Equal(0, c.GetTotalDuplicates());
    }

    [Theory]
    [InlineData("ARG1", false)]
    [InlineData("1", true)]
    [InlineData("S233", true)]
    [InlineData("SR233", true)]
    public void DuplicateStepsCannotRemoveTheBaseCopy(string code, bool euro)
    {
        var c = Load(euro);
        Assert.False(c.ChangeDuplicateQuantity(code, -1));
        c.ChangeQuantity(code, 1);
        c.ChangeQuantity(code, 1);
        Assert.True(c.ChangeDuplicateQuantity(code, 1));
        Assert.Equal(3, c.GetQuantity(code));
        Assert.Equal(2, c.AvailableDuplicates(code));
        Assert.True(c.ChangeDuplicateQuantity(code, -1));
        Assert.True(c.ChangeDuplicateQuantity(code, -1));
        Assert.False(c.ChangeDuplicateQuantity(code, -1));
        Assert.Empty(c.DuplicateStickers);
        Assert.Contains(code, c.OwnedStickers);
        Assert.Equal(1, c.GetQuantity(code));
    }

    [Fact]
    public void LegacyAvailabilityIsReadOnlyAndReservesOneCopy()
    {
        var c = Load();
        c.DuplicateStickers["ARG1"] = 1;
        Assert.Equal(0, c.AvailableDuplicates("ARG1"));
        Assert.False(c.ChangeDuplicateQuantity("ARG1", -1));
        Assert.Empty(c.OwnedStickers);
        Assert.Equal(1, c.DuplicateStickers["ARG1"]);
        c.DuplicateStickers["ARG1"] = 3;
        Assert.Equal(2, c.AvailableDuplicates("ARG1"));
        Assert.Empty(c.OwnedStickers);
        Assert.Equal(3, c.DuplicateStickers["ARG1"]);
        Assert.True(c.ChangeDuplicateQuantity("ARG1", -1));
        Assert.Equal(2, c.GetQuantity("ARG1"));
        Assert.Equal(1, c.AvailableDuplicates("ARG1"));
    }

    [Fact]
    public async Task QueuedExtraRemovalsStopAtOne()
    {
        var c = Load();
        var queue = new CollectionEditQueue();
        for (int i = 0; i < 3; i++) c.ChangeQuantity("ARG1", 1);
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => queue.RunAsync(async () =>
        {
            await Task.Yield();
            c.ChangeDuplicateQuantity("ARG1", -1);
        })));
        Assert.Equal(1, c.GetQuantity("ARG1"));
    }

    [Fact]
    public async Task RapidEditsWaitForPreviousSave()
    {
        var c = Load();
        var queue = new CollectionEditQueue();
        var saved = new List<long>();
        await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => queue.RunAsync(async () =>
        {
            c.ChangeQuantity("ARG1", 1);
            await Task.Yield();
            saved.Add(c.GetQuantity("ARG1"));
        })));
        Assert.Equal(Enumerable.Range(1, 40).Select(n => (long)n), saved);
    }
}
