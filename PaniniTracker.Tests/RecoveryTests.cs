using Microsoft.JSInterop;
using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using PaniniTracker.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace PaniniTracker.Tests;

public partial class AlbumStorageTests
{
    [Theory]
    [InlineData(979)]
    [InlineData(991)]
    [InlineData(508)]
    public async Task RelabelledDefaultIsRejectedBeforeConfirmation(int count)
    {
        var storage = Open();
        var euro = AlbumDefinition.EuroLeague;
        var target = count == 508 ? Fifa : euro;
        var editor = await new AlbumCatalogService(storage).OpenAsync(target.Id);
        var source = count == 508
            ? (await new AlbumCatalogService(storage).OpenAsync(euro.Id)).GetSaveData()
            : FifaFixture(count);
        var file = AlbumStorageService.ExportBackup(target, source);
        var before = new Dictionary<string, string>(js.Items);
        Assert.Throws<InvalidDataException>(() => storage.PrepareBackup(target, editor, file, "wrong.json"));
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ImportBackupAsync(target, file, NoPrompt));
        Assert.Equal(before, js.Items);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("null")]
    [InlineData("[{}]")]
    [InlineData("{")]
    [InlineData("{\"Data\":null}")]
    public async Task BadRootLeavesMemoryAndStorageUnchanged(string json)
    {
        var (storage, current) = await StartRestore();
        var raw = js.Items[Key];
        Assert.Throws<InvalidDataException>(() => storage.PrepareBackup(Fifa, current, json, "test.json"));
        Assert.Equal(raw, js.Items[Key]);
        Assert.Equal(raw, AlbumStorageService.ExportBackup(Fifa, current.GetSaveData()));
    }

    [Theory]
    [InlineData("metadata")]
    [InlineData("missing-id")]
    [InlineData("missing-version")]
    [InlineData("null-owned")]
    [InlineData("extra-field")]
    [InlineData("duplicate-count")]
    public async Task BadEnvelopeCannotBeRestored(string defect)
    {
        var (storage, current) = await StartRestore();
        var raw = js.Items[Key];
        var root = JsonNode.Parse(raw)!.AsObject();
        var data = root["Data"]!.AsObject();
        switch (defect)
        {
            case "metadata":
                root["SchemaVersion"] = 3;
                data["Metadata"] = new JsonObject { ["ARG1"] = new JsonObject { ["Category"] = " " } };
                break;
            case "missing-id": root.Remove("AlbumId"); break;
            case "missing-version": root.Remove("SchemaVersion"); break;
            case "null-owned": data["Owned"] = null; break;
            case "extra-field": data["Other"] = 4; break;
        }
        var file = root.ToJsonString();
        if (defect == "duplicate-count")
            file = file.Replace("\"Duplicates\":{", "\"Duplicates\":{\"ARG1\":5,");
        Assert.Throws<InvalidDataException>(() => storage.PrepareBackup(Fifa, current, file, "bad.json"));
        Assert.Equal(raw, js.Items[Key]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomResetAndRestorePreservesQuantitiesAndMetadata(bool euro)
    {
        var album = euro ? AlbumDefinition.EuroLeague : Fifa;
        var c = new CollectionService(album);
        c.ImportAlbumList("0 | 001-002 | A | Custom\n7 | AA10 AA2 | B | Special");
        c.AddOwnedCodes("001 AA10 UNKNOWN");
        c.ImportDuplicates("001 001");
        c.DuplicateStickers["002"] = 3;
        c.DuplicateStickers["OUTSIDE"] = 4;
        var storage = Open();
        await storage.LoadAsync(album);
        await storage.SaveAsync(album, c.GetSaveData());
        var before = new Dictionary<string,string>(js.Items);
        var plan = storage.PreviewReset(c);
        Assert.Equal(before, js.Items);
        await storage.ResetAsync(c, plan, true, Word);
        Assert.Equal(4, c.AllStickers.Count);
        Assert.Empty(c.DuplicateStickers);
        var p = storage.PrepareBackup(album, c, plan.Backup, "before.json");
        Assert.Equal("4", p.Available.Incoming);
        Assert.Equal("7", p.Metrics[6].Incoming);
        c.LoadData(await storage.RestoreAsync(album, c, p));
        Assert.Equal(before, js.Items);
        Assert.Equal(3, c.GetQuantity("001"));
        Assert.Equal(3, c.GetQuantity("002"));
        Assert.DoesNotContain("002", c.OwnedStickers);
        Assert.Equal("Custom", c.Metadata["001"].Category);
        Assert.Equal(0, c.StickerPages["001"]);
        Assert.Equal(new[] { "AA2", "AA10" }, c.GetAllRows("AA", "ΟΛΑ", "").Select(x => x.Code));
        Assert.Equal(50, c.GetSummary().CompletionPercentage);
        Assert.Throws<InvalidDataException>(() => c.AddOwnedCodes("002"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreviewDistinguishesZeroPageFromAbsent(bool zeroFirst)
    {
        var (storage, c) = await StartRestore();
        if (zeroFirst) c.StickerPages["ARG1"] = 0;
        else c.StickerPages.Remove("ARG1");
        await storage.SaveAsync(Fifa, c.GetSaveData());
        var candidate = c.GetSaveData();
        if (zeroFirst) candidate.Pages.Remove("ARG1");
        else candidate.Pages["ARG1"] = 0;
        var p = storage.PrepareBackup(Fifa, c, AlbumStorageService.ExportBackup(Fifa, candidate), "custom.json");
        Assert.Contains(p.Warnings, warning => warning.Details.Contains("ARG1"));
    }

    [Fact]
    public async Task MaximumQuantityRoundTripsExactly()
    {
        var (storage, c) = await StartRestore();
        var data = Sample("ARG1");
        data.Duplicates["ARG1"] = int.MaxValue;
        var file = AlbumStorageService.ExportBackup(Fifa, data);
        var p = storage.PrepareBackup(Fifa, c, file, "limit.json");
        c.LoadData(await storage.RestoreAsync(Fifa, c, p));
        Assert.Equal(2147483648L, c.GetQuantity("ARG1"));
        Assert.False(c.ChangeQuantity("ARG1", 1));
        Assert.Equal(file, js.Items[Key]);
    }
}

public class RecoveryBoundaryTests
{
    private static readonly AlbumDefinition F = AlbumDefinition.Fifa, E = AlbumDefinition.EuroLeague;
    private static readonly string[] Both = [F.Id, E.Id];
    private static readonly string First = "panini_save_" + F.Id, Second = "panini_save_" + E.Id;
    private const string Theme = "panini_theme", View = "panini_collection_view";
    private readonly FaultStore js = new();
    private readonly AlbumStorageService storage;
    private readonly MultiAlbumBackupService backups;

    public RecoveryBoundaryTests()
    {
        var browser = new BrowserStorageService(js);
        storage = new(browser);
        backups = new(storage, browser, new(storage), new(), new(js), new(js));
        js.Values[First] = FileFor(F, "001");
        js.Values[Second] = FileFor(E, "002");
        js.Values[Theme] = "light";
        js.Values[View] = "list";
    }

    private static string FileFor(AlbumDefinition album, string code, bool empty = false) =>
        AlbumStorageService.ExportBackup(album, new SaveData { All = [code], Owned = empty ? [] : [code] });

    private async Task<MultiPreview> Preview()
    {
        var json = await backups.ExportAsync(await backups.ListAsync(), Both, true);
        js.Values[First] = FileFor(F, "NEW");
        js.Values[Second] = FileFor(E, "NEW");
        js.Values[Theme] = "royal";
        js.Values[View] = "grid";
        return await backups.PreviewDialogAsync(json);
    }

    [Theory]
    [InlineData(Theme, true)]
    [InlineData(View, false)]
    public async Task ChangedSelectedPreferenceRejectsDialogBeforeWrites(string key, bool theme)
    {
        var p = await Preview();
        js.Values.Remove(key);
        await Assert.ThrowsAsync<InvalidDataException>(() => backups.RestoreAsync(p, Both, theme, !theme));
        Assert.Equal(0, js.Writes);
    }

    [Fact]
    public async Task UnselectedSettingsAndAlbumCanChangeIndependently()
    {
        var p = await Preview();
        js.Values[Theme] = "ocean";
        js.Values[First] = FileFor(F, "OTHER");
        await backups.RestoreAsync(p, [E.Id], false, true);
        Assert.Equal(FileFor(E, "002"), js.Values[Second]);
        Assert.Equal(FileFor(F, "OTHER"), js.Values[First]);
        Assert.Equal("ocean", js.Values[Theme]);
        Assert.Equal("list", js.Values[View]);
    }

    [Fact]
    public async Task EuroOnlyExportAndEmptyCollectionPreserveExactState()
    {
        js.Values[Second] = FileFor(E, "002", true);
        var before = new Dictionary<string,string>(js.Values);
        var json = await backups.ExportAsync(await backups.ListAsync(), [E.Id], false);
        var p = await backups.PreviewAsync(json);
        var row = Assert.Single(p.Rows);
        Assert.True(row.Exists);
        Assert.Equal("0", row.Preview!.Metrics[1].Incoming);
        Assert.Equal(before, js.Values);
        Assert.Null(p.Appearance);
        Assert.Equal(0, js.Writes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ReadErrorsBeforeAndAfterWritesNeverReportSuccess(int after)
    {
        var preview = await Preview();
        var before = new Dictionary<string,string>(js.Values);
        js.FailReadAt = after;
        if (after == 0)
            await Assert.ThrowsAsync<JSException>(() => backups.RestoreAsync(preview, Both, false, false));
        else
            await Assert.ThrowsAsync<InvalidDataException>(() => backups.RestoreAsync(preview, Both, false, false));
        Assert.Equal(before, js.Values);
        Assert.Null(backups.LockReason);
        Assert.Equal(after * 2, js.Writes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedSingleVerificationRestoresOriginalOrAbsence(bool absent)
    {
        if (absent) js.Values.Remove(First);
        var c = new CollectionService();
        var saved = await storage.LoadAsync(F);
        if (saved != null) c.LoadData(saved);
        var p = storage.PrepareBackup(F, c, FileFor(F, "003"), "test.json");
        js.FailReadAt = 1;
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.RestoreAsync(F, c, p));
        Assert.Equal(saved == null ? null : FileFor(F, "001"), js.Values.GetValueOrDefault(First));
        Assert.Equal(2, js.Writes);
        Assert.True(storage.CanEdit(F));
    }

    [Fact]
    public async Task RollbackAcknowledgementLostRequiresReadback()
    {
        var p = await Preview();
        var before = new Dictionary<string,string>(js.Values);
        js.FailReadAt = 2;
        js.ThrowAfterWrite = 3;
        await Assert.ThrowsAsync<InvalidDataException>(() => backups.RestoreAsync(p, Both, false, false));
        Assert.Equal(before, js.Values);
        Assert.Equal(4, js.Writes);
        Assert.Null(backups.LockReason);
    }

    [Fact]
    public async Task UnverifiableRollbackBlocksEvenWhenOriginalAppearsPresent()
    {
        var p = await Preview();
        js.ThrowAfterWrite = 1;
        js.FailReadAt = 2;
        await Assert.ThrowsAsync<InvalidDataException>(() => backups.RestoreAsync(p, Both, false, false));
        Assert.NotNull(backups.LockReason);
        Assert.NotNull(backups.Recovery);
        Assert.False(storage.CanEdit(F));
        Assert.False(storage.CanEdit(E));
        Assert.Equal(2, js.Writes);
    }

    [Fact]
    public async Task EarlierImportHelperCannotCommitAfterAnInterveningChange()
    {
        await storage.LoadAsync(F);
        var newer = FileFor(F, "OTHER");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            storage.ImportBackupAsync(F, FileFor(F, "NEW"), () =>
            {
                js.Values[First] = newer;
                return Task.FromResult(true);
            }));
        Assert.Equal(newer, js.Values[First]);
        Assert.Equal(0, js.Writes);
    }

    private sealed class FaultStore : IJSRuntime
    {
        public Dictionary<string, string> Values { get; } = new();
        public int Writes, FailReadAt = -1, ThrowAfterWrite = -1;
        public ValueTask<T> InvokeAsync<T>(string id, CancellationToken token, object?[]? args) => InvokeAsync<T>(id, args);
        public ValueTask<T> InvokeAsync<T>(string id, object?[]? args)
        {
            var key = (string)args![0]!;
            var raw = Values.GetValueOrDefault(key);
            if (id == "localStorage.getItem")
            {
                if (Writes == FailReadAt)
                {
                    FailReadAt = -1;
                    throw new JSException("SecurityError");
                }
                return ValueTask.FromResult((T)(object)raw!);
            }
            if (id == "localStorage.setItem")
            {
                Values[key] = (string)args[1]!;
                return ValueTask.FromResult(default(T)!);
            }
            Assert.True(id is "paniniTryWrite" or "paniniRemoveIfCurrent");
            if ((string?)args[1] != raw) return ValueTask.FromResult((T)(object)false);
            if (id == "paniniRemoveIfCurrent") Values.Remove(key);
            else Values[key] = (string)args[2]!;
            if (++Writes == ThrowAfterWrite) throw new JSException("lost acknowledgement");
            return ValueTask.FromResult((T)(object)true);
        }
    }
}
