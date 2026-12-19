using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using PaniniTracker.Web.Services;
using static PaniniTracker.Core.Services.StickerCorrectionService;
using Xunit;

namespace PaniniTracker.Tests;

public partial class AlbumStorageTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RollbackConflictLocksEditorWithoutOverwritingAnotherTab(bool interveningWrite)
    {
        var (_, c) = await StartRestore();
        var fault = new RollbackFault(js, interveningWrite);
        var storage = new AlbumStorageService(new(fault));
        await storage.LoadAsync(Fifa);
        var plan = storage.PreviewUnknown(c, ["UNKNOWN"], true);
        js.FailNextRead = true;
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            storage.ApplyUnknownAsync(c, plan, Inspect(c, "ARG12")));
        Assert.Equal(2, fault.Attempts);
        Assert.False(storage.CanEdit(Fifa));
        Assert.Contains("UNKNOWN", c.IgnoredCodes);
        Assert.Equal(0, c.GetQuantity("ARG12"));
        if (interveningWrite) Assert.Equal("NEWER", js.Items[Key]);
    }

    private sealed class RollbackFault(MemoryJs inner, bool intervene) : Microsoft.JSInterop.IJSRuntime
    {
        public int Attempts { get; private set; }
        public ValueTask<T> InvokeAsync<T>(string id, CancellationToken token, object?[]? args) =>
            InvokeAsync<T>(id, args);
        public ValueTask<T> InvokeAsync<T>(string id, object?[]? args)
        {
            if (id == "paniniTryWrite" && ++Attempts == 2)
            {
                if (intervene) inner.Items[Key] = "NEWER";
                else throw new Microsoft.JSInterop.JSException("Rollback unavailable");
            }
            return inner.InvokeAsync<T>(id, args);
        }
    }

    private static CollectionService Synthetic()
    {
        var c = new CollectionService(AlbumDefinition.EuroLeague);
        c.LoadData(new()
        {
            All = ["468","001","CUSTOM01","S234","SR243","ARG12","MEX1","COC12","BRA20"],
            Metadata = new() { ["S234"] = new(null,"Rare"), ["SR243"] = new(null,"Super-Rare") },
            Ignored = ["AGR12","MEXO1","469","S2344","SR2243","001","MEX1","CUSTOM"],
            Owned = ["MEX1"], Duplicates = new() { ["MEX1"] = 1 }
        });
        return c;
    }

    [Theory]
    [InlineData("AGR12","ARG12")]
    [InlineData("MEXO1","MEX1")]
    [InlineData("COC122","COC12")]
    [InlineData("S2344","S234")]
    [InlineData("SR2243","SR243")]
    [InlineData("AR12","ARG12")]
    [InlineData("001","001")]
    [InlineData(" custom01 ","CUSTOM01")]
    public void LocalSuggestions(string input, string expected)
    {
        var c = Synthetic();
        var hints = Suggest(c, input);
        Assert.Equal(expected, hints.First());
        Assert.InRange(hints.Length, 1, 3);
        Assert.Equal(hints, Suggest(c, input));
        c.AllStickers.Remove(expected);
        Assert.DoesNotContain(expected, Suggest(c, input));
    }

    [Theory]
    [InlineData("469")]
    [InlineData("BRA21")]
    [InlineData("XYZ99")]
    public void Conservative(string code) => Assert.Empty(Suggest(Synthetic(), code));

    [Theory]
    [InlineData(" ")]
    [InlineData("ARG1-12")]
    [InlineData("001 468")]
    [InlineData("001,468")]
    [InlineData("001;")]
    [InlineData("FWC1")]
    public void RejectInvalidTarget(string input) => Assert.Null(Inspect(Synthetic(), input));

    [Theory]
    [InlineData("468","Βασικό")]
    [InlineData("001","Βασικό")]
    [InlineData("custom01","Βασικό")]
    [InlineData("s234","Rare")]
    [InlineData("SR243","Super-Rare")]
    public void OnePhysicalCopy(string code, string edition)
    {
        var c = Synthetic();
        var target = Inspect(c, code)!;
        Assert.Equal(edition, target.Edition);
        var data = Candidate(c, ["AGR12"], target, false, false);
        Assert.Contains(target.Code, data.Owned);
        Assert.DoesNotContain("AGR12", data.Ignored);
        Assert.Contains("AGR12", c.IgnoredCodes);
        Assert.DoesNotContain(target.Code, data.Duplicates.Keys);
        c.LoadData(data);
        Assert.Equal(2, c.GetStatistics().All.Owned);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ExistingCopy(bool legacy, bool add)
    {
        var c = Synthetic();
        if (legacy) { c.OwnedStickers.Clear(); c.DuplicateStickers["MEX1"] = 2; }
        var target = Inspect(c, "MEX1");
        if (legacy && add)
            Assert.Throws<InvalidDataException>(() => Candidate(c, ["MEXO1"], target, true, false));
        c.LoadData(Candidate(c, ["MEXO1"], target, add, legacy));
        Assert.Equal(add ? 3 : 2, c.GetQuantity("MEX1"));
        Assert.Equal(add ? 2 : 1, c.AvailableDuplicates("MEX1"));
        Assert.Equal(!legacy || add, c.OwnedStickers.Contains("MEX1"));
        Assert.Contains("MEX1", c.IgnoredCodes);
    }

    [Fact]
    public void RecheckAndExportAreReadOnly()
    {
        var c = Synthetic();
        var before = AlbumStorageService.ExportBackup(c.Album, c.GetSaveData());
        Assert.Equal(["001"], Filter(c, "", Recognition.Missing));
        Assert.Equal(["MEX1"], Filter(c, "", Recognition.Owned));
        Assert.Equal(6, Filter(c, "", Recognition.Unknown).Length);
        Assert.Equal(2, Filter(c, "meX").Length);
        Assert.Equal(["SR2243"], Filter(c, "r22"));
        Assert.Contains("AGR12", Text(c.Album, Filter(c, "")));
        Assert.DoesNotContain("AGR12", Text(c.Album, Filter(c, "S2")));
        Assert.Equal(before, AlbumStorageService.ExportBackup(c.Album, c.GetSaveData()));
    }

    [Fact]
    public void FilterAcrossPagesAndBoundedSuggestions()
    {
        var c = Synthetic();
        for (int i = 0; i < 20000; i++)
        {
            c.AllStickers.Add($"ITEM{i}");
            c.IgnoredCodes.Add($"OLD{i}");
        }
        var longCode = new string('A', 5000);
        c.IgnoredCodes.Add(longCode);
        Assert.Empty(Suggest(c, longCode));
        Assert.Contains(longCode, Text(c.Album, [longCode]));
        var rows = Filter(c, "old");
        Assert.Equal(20000, rows.Length);
        Assert.Contains("OLD19999", Text(c.Album, rows));
        var data = Candidate(c, rows, null, false, false);
        Assert.Equal(9, data.Ignored.Count);
        Assert.Contains("MEXO1", data.Ignored);
        Assert.Equal(20009, c.IgnoredCodes.Count);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("quantity")]
    [InlineData("list")]
    [InlineData("ignored")]
    [InlineData("other")]
    [InlineData("external")]
    public async Task UnknownStale(string change)
    {
        var (storage,c) = await StartRestore();
        var plan = storage.PreviewUnknown(c, c.IgnoredCodes, false);
        if (change == "quantity") c.ChangeQuantity("ARG1", 1);
        if (change == "list") c.AllStickers.Remove("ARG2");
        if (change == "ignored") c.IgnoredCodes.Add("NEW");
        if (change == "external") js.Items[Key] = "OTHER";
        var before = js.Items[Key];
        if (change != "cancel")
            await Assert.ThrowsAsync<InvalidDataException>(() => storage.ApplyUnknownAsync(change == "other" ? Synthetic() : c, plan));
        Assert.Equal(before, js.Items[Key]);
        Assert.Contains("UNKNOWN", c.IgnoredCodes);
    }

    [Theory]
    [InlineData(true, "quota")]
    [InlineData(false, "quota")]
    [InlineData(true, "rollback")]
    [InlineData(false, "rollback")]
    [InlineData(true, "unverified")]
    public async Task UnknownWriteFailure(bool correct, string failure)
    {
        var (storage,c) = await StartRestore();
        c.IgnoredCodes.Add("ABC");
        await storage.SaveAsync(Fifa, c.GetSaveData());
        var before = js.Items[Key];
        var plan = storage.PreviewUnknown(c, correct ? ["UNKNOWN"] : c.IgnoredCodes, correct);
        js.Fail = failure == "quota";
        js.FailNextRead = failure == "rollback";
        js.Mismatch = failure == "unverified";
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            storage.ApplyUnknownAsync(c, plan, correct ? Inspect(c,"ARG12") : null));
        Assert.Equal(2, c.IgnoredCodes.Count);
        Assert.Equal(0, c.GetQuantity("ARG12"));
        Assert.Equal(!js.Mismatch, storage.CanEdit(Fifa));
        if (!js.Mismatch) Assert.Equal(before, js.Items[Key]);
    }

    [Fact]
    public async Task OneConfirmedWriteAndBackupCompatibility()
    {
        var (storage,c) = await StartRestore();
        var plan = storage.PreviewUnknown(c, ["UNKNOWN"], true);
        var before = js.Writes;
        var target = Inspect(c, "ARG12");
        await storage.ApplyUnknownAsync(c, plan, target);
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ApplyUnknownAsync(c, plan, target));
        Assert.Equal(before + 1, js.Writes);
        Assert.Equal(1, c.GetQuantity("ARG12"));
        Assert.Empty(c.IgnoredCodes);
        var single = storage.PrepareBackup(Fifa, c, js.Items[Key], "sample.json");
        Assert.Equal(Fifa.Id, single.AlbumId);
        var multi = new MultiAlbumBackupService(storage, new(js), new(storage), new(), new(js), new(js));
        var json = await multi.ExportAsync(await multi.ListAsync(), [Fifa.Id], false);
        Assert.Contains((await multi.PreviewAsync(json)).Rows, r => r.Id == Fifa.Id && r.Valid);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteOnlyIgnored(bool all)
    {
        var (storage,c) = await StartRestore();
        c.IgnoredCodes.Add("ARG1");
        await storage.SaveAsync(Fifa, c.GetSaveData());
        var plan = storage.PreviewUnknown(c, all ? c.IgnoredCodes : ["ARG1"], false);
        var writes = js.Writes;
        await storage.ApplyUnknownAsync(c, plan);
        Assert.Equal(writes + 1, js.Writes);
        Assert.Equal(2, c.GetQuantity("ARG1"));
        Assert.Equal(all ? 0 : 1, c.IgnoredCodes.Count);
    }

    [Fact]
    public async Task EditQueueRejectsOverlappingPreview()
    {
        var (storage,c) = await StartRestore();
        var plan = storage.PreviewUnknown(c, ["UNKNOWN"], true);
        var target = Inspect(c, "ARG12");
        var queue = new CollectionEditQueue();
        var gate = new TaskCompletionSource();
        var first = queue.RunAsync(async () => {
            await gate.Task;
            c.ChangeQuantity("ARG12", 1);
            await storage.SaveAsync(Fifa, c.GetSaveData());
        });
        var next = queue.RunAsync(() => storage.ApplyUnknownAsync(c, plan, target));
        gate.SetResult();
        await first;
        await Assert.ThrowsAsync<InvalidDataException>(() => next);
        Assert.Equal(1, c.GetQuantity("ARG12"));
        Assert.Contains("UNKNOWN", c.IgnoredCodes);
    }
}
