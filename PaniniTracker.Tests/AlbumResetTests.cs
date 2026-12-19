using System.Text.Json;
using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using PaniniTracker.Web.Services;
using Xunit;

namespace PaniniTracker.Tests;

public partial class AlbumStorageTests
{
    [Fact]
    public async Task InvalidExternalResetStateBlocksFurtherEdits()
    {
        var (storage,c) = await StartRestore();
        var preview = storage.PreviewReset(c);
        js.Items[Key] = "{}";
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ResetAsync(c, preview, true, Word));
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.RefreshResetAsync(c));
        Assert.False(storage.CanEdit(Fifa));
        Assert.Equal(preview.Backup, AlbumStorageService.ExportBackup(Fifa, c.GetSaveData()));
        Assert.Equal("{}", js.Items[Key]);
    }

    private const string Word = "ΜΗΔΕΝΙΣΜΟΣ";

    [Theory]
    [InlineData(false, Word)]
    [InlineData(true, "")]
    [InlineData(true, "μηδενισμος")]
    [InlineData(true, "ΜΗΔΕΝΙΣΜΟΣ!")]
    [InlineData(true, "ΜΗΔΕΝΙΣΜΟS")]
    [InlineData(true, "ΜΗΔΕΝ ΙΣΜΟΣ")]
    public async Task ResetRequiresExplicitConsent(bool accepted, string word)
    {
        var (storage,c) = await StartRestore();
        var preview = storage.PreviewReset(c);
        var writes = js.Writes;
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ResetAsync(c, preview, accepted, word));
        Assert.Equal(writes, js.Writes);
        Assert.Equal(preview.Backup, js.Items[Key]);
    }

    [Theory]
    [InlineData(979)]
    [InlineData(991)]
    public async Task ResetKeepsScopedSaveAheadOfLegacy(int count)
    {
        var storage = Open();
        var old = FifaFixture(count);
        old.Owned = ["ARG1"];
        var raw = js.Items[Old] = JsonSerializer.Serialize(old);
        var c = await new AlbumCatalogService(storage).OpenAsync(Fifa.Id);
        var plan = storage.PreviewReset(c);
        Assert.Equal(991, plan.Total);
        Assert.False(plan.Custom);
        var writes = js.Writes;
        await storage.ResetAsync(c, plan, true, " " + Word + " ");
        var reopened = await new AlbumCatalogService(Open()).OpenAsync(Fifa.Id);
        Assert.Equal(writes + 1, js.Writes);
        Assert.Equal(raw, js.Items[Old]);
        Assert.Empty(reopened.OwnedStickers);
        Assert.Empty(reopened.DuplicateStickers);
        Assert.Empty(reopened.IgnoredCodes);
        Assert.Equal(991, reopened.GetStatistics().Base.Missing);
        Assert.Equal(991, TradeListService.Create(Fifa, reopened, new(TradeKind.Missing)).Count);
        Assert.Equal(0, (await new AlbumCatalogService(Open()).PreviewAsync(Fifa.Id)).Owned);
        Assert.False(ResetPreview.HasProgress(reopened));
        Assert.Throws<InvalidDataException>(() => storage.PreviewReset(c));
    }

    [Fact]
    public async Task PreviewCancelBackupAndRestore()
    {
        var (storage,c) = await StartRestore();
        c.DuplicateStickers["BRA1"] = 3;
        await storage.SaveAsync(Fifa, c.GetSaveData());
        var writes = js.Writes;
        var before = js.Items[Key];
        var plan = storage.PreviewReset(c);
        Assert.Equal(2, plan.Basic);
        Assert.Equal(3, plan.Available);
        Assert.Equal(2, plan.DuplicateCodes);
        Assert.Equal(5, plan.Physical);
        Assert.Equal(1, plan.Unknown);
        Assert.Equal(before, plan.Backup);
        plan.Cancel();
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ResetAsync(c, plan, true, Word));
        Assert.Equal(writes, js.Writes);
        Assert.Equal(before, js.Items[Key]);
        plan = storage.PreviewReset(c);
        await storage.ResetAsync(c, plan, true, Word);
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ResetAsync(c, plan, true, Word));
        Assert.Equal(writes + 1, js.Writes);
        var restore = storage.PrepareBackup(Fifa, c, plan.Backup, "before.json");
        var restored = await storage.RestoreAsync(Fifa, c, restore);
        Assert.Equal(3, restored.Duplicates["BRA1"]);
        Assert.Equal(before, AlbumStorageService.ExportBackup(Fifa, restored));
    }

    [Theory]
    [InlineData("extra")]
    [InlineData("orphan")]
    [InlineData("ignored")]
    [InlineData("all")]
    public async Task ResetEuroProgress(string kind)
    {
        var (storage,_) = await StartRestore();
        var fifa = js.Items[Key];
        js.Items["panini_theme"] = "light";
        js.Items["panini_collection_view"] = "grid";
        var album = AlbumDefinition.EuroLeague;
        var c = await new AlbumCatalogService(storage).OpenAsync(album.Id);
        if (kind is "extra" or "all") c.AddOwnedCodes("S233 SR243");
        if (kind is "orphan" or "all") c.DuplicateStickers["2"] = 3;
        if (kind is "ignored" or "all") c.IgnoredCodes.Add("BAD");
        if (kind == "all") c.AddOwnedCodes("1");
        await storage.SaveAsync(album, c.GetSaveData());
        var preview = storage.PreviewReset(c);
        Assert.Equal(508, preview.Total);
        Assert.False(preview.Custom);
        Assert.Equal(kind is "extra" or "all" ? 2 : 0, preview.Extra);
        var metadata = JsonSerializer.Serialize(c.Metadata);
        var pages = JsonSerializer.Serialize(c.StickerPages);
        await storage.ResetAsync(c, preview, true, Word);
        var reopened = await new AlbumCatalogService(Open()).OpenAsync(album.Id);
        Assert.Equal(468, reopened.GetStatistics().Base.Missing);
        Assert.Equal(40, reopened.GetStatistics().Extras.Missing);
        Assert.Equal(20, reopened.GetMissingRows("", "ΟΛΑ", "Σελίδα", "Rare", true).Count);
        Assert.Equal(20, reopened.GetMissingRows("", "ΟΛΑ", "Σελίδα", "Super-Rare", true).Count);
        Assert.False(ResetPreview.HasProgress(reopened));
        Assert.Equal(metadata, JsonSerializer.Serialize(reopened.Metadata));
        Assert.Equal(pages, JsonSerializer.Serialize(reopened.StickerPages));
        Assert.Equal(fifa, js.Items[Key]);
        Assert.Equal("light", js.Items["panini_theme"]);
        Assert.Equal("grid", js.Items["panini_collection_view"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomResetKeepsMetadataAndVersion(bool emptyMetadata)
    {
        var data = new SaveData { All = ["001","C02"], Owned = ["001"], Pages = new() { ["001"] = 17 },
            Metadata = emptyMetadata ? new() : new() { ["C02"] = new("Club", "Stars") } };
        js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, data);
        var storage = Open();
        var c = await new AlbumCatalogService(storage).OpenAsync(Fifa.Id);
        var plan = storage.PreviewReset(c);
        Assert.True(plan.Custom);
        await storage.ResetAsync(c, plan, true, Word);
        data.Owned.Clear();
        Assert.Equal(AlbumStorageService.ExportBackup(Fifa, data), js.Items[Key]);
    }

    [Theory]
    [InlineData("same-count")]
    [InlineData("list")]
    [InlineData("page")]
    [InlineData("album")]
    [InlineData("external")]
    [InlineData("queued")]
    public async Task StaleReset(string change)
    {
        var (storage,c) = await StartRestore();
        var plan = storage.PreviewReset(c);
        if (change == "same-count") { c.IgnoredCodes.Clear(); c.IgnoredCodes.Add("NEW"); }
        if (change == "list") c.AllStickers.Add("NEW1");
        if (change == "page") c.StickerPages["ARG1"]++;
        if (change == "external")
        {
            var next = c.GetSaveData();
            next.Ignored = ["NEW"];
            js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, next);
        }
        var queue = new CollectionEditQueue();
        var gate = new TaskCompletionSource();
        var edit = queue.RunAsync(async () => {
            await gate.Task;
            if (change != "queued") return;
            c.ChangeQuantity("ARG2", 1);
            await storage.SaveAsync(Fifa, c.GetSaveData());
        });
        var reset = queue.RunAsync(() => storage.ResetAsync(change == "album" ? Synthetic() : c, plan, true, Word));
        gate.SetResult();
        await edit;
        await Assert.ThrowsAsync<InvalidDataException>(() => reset);
        Assert.True(ResetPreview.HasProgress(c));
        if (change == "external")
        {
            Assert.True(await storage.RefreshResetAsync(c));
            Assert.Contains("NEW", c.IgnoredCodes);
            Assert.Equal(js.Items[Key], storage.PreviewReset(c).Backup);
        }
    }

    [Theory]
    [InlineData("quota")]
    [InlineData("verify")]
    [InlineData("rollback")]
    [InlineData("intervene")]
    public async Task ResetFaults(string fault)
    {
        var (_,c) = await StartRestore();
        var before = js.Items[Key];
        var storage = fault is "rollback" or "intervene"
            ? new AlbumStorageService(new(new RollbackFault(js, fault == "intervene"))) : Open();
        await storage.LoadAsync(Fifa);
        var plan = storage.PreviewReset(c);
        js.Fail = fault == "quota";
        js.FailNextRead = !js.Fail;
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ResetAsync(c, plan, true, Word));
        Assert.Equal(before, AlbumStorageService.ExportBackup(Fifa, c.GetSaveData()));
        Assert.Equal(fault is "quota" or "verify", storage.CanEdit(Fifa));
        if (storage.CanEdit(Fifa)) Assert.Equal(before, js.Items[Key]);
        if (fault == "intervene") Assert.Equal("NEWER", js.Items[Key]);
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ResetAsync(c, plan, true, Word));
    }
}
