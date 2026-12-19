using Microsoft.JSInterop;
using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using PaniniTracker.Web.Services;
using System.Text.Json;
using Xunit;

namespace PaniniTracker.Tests;

public partial class AlbumStorageTests
{
    private static CollectionService Inventory()
    {
        var c = new CollectionService();
        c.ImportAlbumList("1 | ARG1-ARG3");
        return c;
    }

    private static string Snapshot(CollectionService c) => JsonSerializer.Serialize(c.GetSaveData());

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(0, 3, 3)]
    [InlineData(1, 2, 3)]
    [InlineData(3, 1, 4)]
    public void EachOccurrenceIsAPhysicalCopy(int initial, int add, int expected)
    {
        var c = Inventory();
        for (int i = 0; i < initial; i++) c.AddOwnedCodes("arg1 ARG1");
        c.ImportDuplicates(string.Join(" ", Enumerable.Repeat("arg1", add)));
        Assert.Contains("ARG1", c.OwnedStickers);
        Assert.Equal(expected, c.GetQuantity("ARG1"));
        Assert.Equal(expected - 1, c.AvailableDuplicates("ARG1"));
        Assert.Equal(expected, c.GetStatistics().All.Copies);
        Assert.Equal(expected - 1, TradeListService.Create(Fifa, c, new(TradeKind.Duplicates)).Available);
        Assert.All(c.DuplicateStickers, pair => Assert.True(pair.Value > 0 && c.OwnedStickers.Contains(pair.Key)));
    }

    [Fact]
    public void AllUnknownCannotBeAppliedEvenWithConsent()
    {
        var c = Inventory();
        var before = Snapshot(c);
        var plan = c.PrepareQuantities("X Y X", QuantityMode.Copies);
        Assert.Equal(0, plan.ValidCount);
        Assert.Equal(new[] { "X", "Y", "X" }, plan.Unknown);
        Assert.Throws<InvalidDataException>(() => plan.Apply(validOnly: true));
        Assert.Equal(before, Snapshot(c));
    }

    [Fact]
    public void RangesAndRepeatedRemovalTakeOnlyOneCopyPerCode()
    {
        var c = Inventory();
        c.AddOwnedCodes("arg1-2 ARG2 abc");
        c.AddOwnedCodes("ARG1");
        Assert.Equal(2, c.RemoveOwnedCodes("ARG1-3 arg1 abc"));
        Assert.Single(c.OwnedStickers);
        Assert.Equal(1, c.GetQuantity("ARG1"));
        Assert.Empty(c.DuplicateStickers);
        Assert.False(c.ChangeDuplicateQuantity("ARG1", -1));
        Assert.Equal(1, c.RemoveOwnedCodes("arg1-2"));
        Assert.Equal(0, c.RemoveOwnedCodes("arg1-3"));
        Assert.Equal(3, c.GetSummary().Missing);
        Assert.Contains("ABC", c.IgnoredCodes);
    }

    [Theory]
    [InlineData(1, QuantityMode.Remove)]
    [InlineData(2, QuantityMode.Remove)]
    [InlineData(5, QuantityMode.Remove)]
    [InlineData(1, QuantityMode.Add)]
    [InlineData(2, QuantityMode.Add)]
    [InlineData(5, QuantityMode.Add)]
    [InlineData(3, QuantityMode.Copies)]
    public void LegacyChangesRequireSeparateConsent(int copies, QuantityMode mode)
    {
        var c = Inventory();
        c.DuplicateStickers["ARG1"] = copies;
        c.DuplicateStickers["ARG3"] = 4;
        var before = Snapshot(c);
        var plan = c.PrepareQuantities("ARG1 ARG2 UNKNOWN", mode);
        Assert.Equal("ARG1", Assert.Single(plan.Legacy));
        Assert.Equal(copies, c.GetQuantity("ARG1"));
        Assert.Equal(copies - 1, c.AvailableDuplicates("ARG1"));
        Assert.Throws<InvalidDataException>(() => plan.Apply(validOnly: true));
        Assert.Equal(before, Snapshot(c));
        plan.Apply(validOnly: true, legacyConfirmed: true);
        long after = copies + (mode == QuantityMode.Remove ? -1 : 1);
        Assert.Equal(after, c.GetQuantity("ARG1"));
        Assert.Equal(after > 0, c.OwnedStickers.Contains("ARG1"));
        Assert.Equal(Math.Max(0, after - 1), c.AvailableDuplicates("ARG1"));
        Assert.Equal(4, c.DuplicateStickers["ARG3"]);
        Assert.DoesNotContain("ARG3", c.OwnedStickers);
        Assert.Throws<InvalidDataException>(() => plan.Apply(true, true));
    }

    [Fact]
    public void ReplacementPreservesOrphansMetadataAndLeadingZeroes()
    {
        var c = new CollectionService(Other);
        c.ImportAlbumList("1 | 001-003 | Club | Category");
        c.DuplicateStickers["001"] = 2;
        c.IgnoredCodes.Add("002");
        var before = Snapshot(c);
        Assert.Throws<InvalidDataException>(() => c.ImportAlbumList("2 | 002-003"));
        Assert.Equal(before, Snapshot(c));
        c.ImportDuplicates("002 002");
        Assert.Equal(2, c.GetQuantity("002"));
        Assert.Contains("002", c.IgnoredCodes);
        Assert.Equal("Club", c.Metadata["002"].Group);
    }

    [Fact]
    public void OverflowRejectsWholeOperationAndDecrementStillWorks()
    {
        var c = Inventory();
        c.AddOwnedCodes("ARG1 ARG3");
        c.DuplicateStickers["ARG3"] = int.MaxValue - 1;
        c.ImportDuplicates("ARG3");
        var before = Snapshot(c);
        Assert.Equal(1L + int.MaxValue, c.GetQuantity("ARG3"));
        Assert.Equal(2L + int.MaxValue, c.GetStatistics().All.Copies);
        Assert.False(c.ChangeQuantity("ARG3", 1));
        Assert.False(c.ChangeQuantity("ARG1", 1));
        Assert.Throws<InvalidDataException>(() => c.AddOwnedCodes("BAD ARG2 ARG3"));
        Assert.Throws<InvalidDataException>(() => c.ImportDuplicates("ARG2 ARG3"));
        Assert.Equal(before, Snapshot(c));
        Assert.True(c.ChangeQuantity("ARG3", -1));
        Assert.True(c.ChangeQuantity("ARG1", 1));
        Assert.Equal(int.MaxValue, c.GetTotalDuplicates());
    }

    [Fact]
    public async Task MixedImportFailureRestoresLegacySnapshotThenRetries()
    {
        var c = Inventory();
        c.DuplicateStickers["ARG1"] = 3;
        var storage = Open();
        var original = js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, c.GetSaveData());
        await storage.LoadAsync(Fifa);
        var plan = c.PrepareQuantities("ARG1 ARG2 ARG2 BAD", QuantityMode.Copies);
        plan.Apply(true, true);
        js.Fail = true;
        await Assert.ThrowsAsync<JSException>(() => storage.SaveAsync(Fifa, c.GetSaveData()));
        Assert.True(storage.TryRestoreSnapshot(Fifa, out var saved));
        c.LoadData(saved);
        Assert.Equal(original, AlbumStorageService.ExportBackup(Fifa, c.GetSaveData()));
        Assert.Equal(original, js.Items[Key]);
        js.Fail = false;
        c.PrepareQuantities("ARG1 ARG2 ARG2 BAD", QuantityMode.Copies).Apply(true, true);
        await storage.SaveAsync(Fifa, c.GetSaveData());
        var reopened = Inventory();
        reopened.LoadData((await storage.LoadAsync(Fifa))!);
        Assert.Equal(4, reopened.GetQuantity("ARG1"));
        Assert.Equal(2, reopened.GetQuantity("ARG2"));
        Assert.Empty(reopened.IgnoredCodes);
        Assert.Equal(Snapshot(c), Snapshot(reopened));
    }

    [Theory]
    [InlineData("unknown-owned")]
    [InlineData("repeated")]
    [InlineData("collision")]
    [InlineData("negative")]
    [InlineData("missing-list")]
    [InlineData("duplicate-field")]
    [InlineData("sum")]
    public async Task AmbiguousSavesBlockEditsWithoutRewriting(string scenario)
    {
        var data = Sample("ARG1");
        switch (scenario)
        {
            case "unknown-owned": data.Owned.Add("OUTSIDE"); break;
            case "repeated": data.All.Add("ARG1"); break;
            case "collision": data.Duplicates["arg1"] = 1; break;
            case "negative": data.Duplicates["ARG1"] = -1; break;
            case "missing-list": data.All.Clear(); data.Owned.Clear(); data.Pages.Clear(); break;
            case "sum": data.Duplicates["ARG1"] = int.MaxValue; data.Duplicates["OUTSIDE"] = 1; break;
        }
        var raw = AlbumStorageService.ExportBackup(Fifa, data);
        if (scenario == "duplicate-field")
            raw = raw.Replace("\"Owned\":", "\"Owned\":[],\"Owned\":");
        js.Items[Key] = raw;
        var storage = Open();
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.LoadAsync(Fifa));
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.SaveAsync(Fifa, Sample("ARG2")));
        Assert.Equal(raw, js.Items[Key]);
        Assert.Equal(0, js.Writes);
    }

    [Fact]
    public async Task LegacyOutsideAndZeroEntriesSurviveReadAndUnrelatedWrites()
    {
        var c = Inventory();
        c.DuplicateStickers["OUTSIDE"] = 7;
        c.DuplicateStickers["ARG1"] = 0;
        c.DuplicateStickers["ARG2"] = 3;
        c.IgnoredCodes.Add("ARG3");
        var raw = js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, c.GetSaveData());
        var storage = Open();
        var loaded = await new AlbumCatalogService(storage).OpenAsync(Fifa.Id);
        Assert.Equal(2, loaded.GetTotalDuplicates());
        Assert.Equal(2, Assert.Single(loaded.GetDuplicateRows("", "ΟΛΑ", "")).Count);
        Assert.Equal(2, loaded.GetStatistics().All.Duplicates);
        Assert.Equal(2, TradeListService.Create(Fifa, loaded, new(TradeKind.Duplicates)).Available);
        Assert.Equal(raw, js.Items[Key]);
        loaded.AddOwnedCodes("ARG3");
        await storage.SaveAsync(Fifa, loaded.GetSaveData());
        var saved = await storage.LoadAsync(Fifa);
        Assert.Equal(c.DuplicateStickers, saved!.Duplicates);
        Assert.Contains("ARG3", saved.Ignored);
    }
}
