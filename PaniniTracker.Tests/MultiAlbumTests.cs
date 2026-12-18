using Microsoft.JSInterop;
using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using PaniniTracker.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace PaniniTracker.Tests;

public class MultiAlbumTests
{
    private static readonly AlbumDefinition F = AlbumDefinition.Fifa, E = AlbumDefinition.EuroLeague;
    private static readonly string[] Both = [F.Id, E.Id];
    private static readonly string First = "panini_save_" + F.Id, Second = "panini_save_" + E.Id;
    private readonly Store js = new();
    private readonly MultiAlbumBackupService service;
    private readonly AlbumStorageService storage;

    public MultiAlbumTests()
    {
        var browser = new BrowserStorageService(js);
        storage = new(browser);
        service = new(storage, browser, new(storage), new(), new(js), new(js));
        js.Values[First] = Sample(F, "ABC1");
        js.Values[Second] = Sample(E, "42");
        js.Values["unrelated"] = "PRIVATE";
        js.Values["panini_theme"] = "royal";
        js.Values["panini_collection_view"] = "grid";
    }

    private static string Sample(AlbumDefinition album, string code) =>
        AlbumStorageService.ExportBackup(album, new SaveData
        {
            All = [code], Owned = [code], Ignored = ["X"], Pages = new() { [code] = 1 },
            Duplicates = new() { [code] = 3 }
        });

    private async Task<string> Export(bool prefs = false) =>
        await service.ExportAsync(await service.ListAsync(), Both, prefs);

    private async Task<MultiPreview> Changed(bool prefs = false)
    {
        var file = await Export(prefs);
        js.Values[First] = Sample(F, "DIFFERENT");
        js.Values[Second] = Sample(E, "19");
        return await service.PreviewAsync(file);
    }

    [Fact]
    public async Task RoundTripAndSelection()
    {
        var one = await service.ExportAsync(await service.ListAsync(), [F.Id], false);
        Assert.DoesNotContain("Appearance", one);
        Assert.DoesNotContain("PRIVATE", one);
        Assert.Single((await service.PreviewAsync(one)).Rows);
        var original = js.Values[First];
        var preview = await Changed(true);
        var untouched = js.Values[Second];
        js.Values["panini_theme"] = "light";
        js.Values["panini_collection_view"] = "list";
        Assert.Equal(0, js.Writes);
        await service.RestoreAsync(preview, [F.Id], true, false);
        Assert.Equal(original, js.Values[First]);
        Assert.Equal(untouched, js.Values[Second]);
        Assert.Equal("royal", js.Values["panini_theme"]);
        Assert.Equal("list", js.Values["panini_collection_view"]);
        Assert.Equal("PRIVATE", js.Values["unrelated"]);
    }

    [Fact]
    public async Task EuroExtrasAndSingleBackupRemainIntact()
    {
        js.Values.Remove(Second);
        var euro = await new AlbumCatalogService(storage).OpenAsync(E.Id);
        euro.AddOwnedCodes("S233 SR234 BAD1");
        euro.ChangeQuantity("SR234", 1);
        await storage.SaveAsync(E, euro.GetSaveData());
        var original = js.Values[Second];
        var file = await Export();
        await Assert.ThrowsAsync<InvalidDataException>(() => service.PreviewAsync(original));
        Assert.Throws<InvalidDataException>(() => storage.PrepareBackup(E, euro, file, "multi"));
        js.Values.Remove(Second);
        var p = await service.PreviewAsync(file);
        Assert.False(p.Rows[1].Exists);
        await service.RestoreAsync(p, Both, false, false);
        Assert.Equal(original, js.Values[Second]);
    }

    [Fact]
    public async Task LegacyDoesNotMigrateDuringPreview()
    {
        js.Values.Remove(First);
        js.Values.Remove(Second);
        var fifa = new CollectionService();
        fifa.ImportAlbumList(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "PANINI_FIFA2026_ALBUM_LIST.txt")));
        var legacy = js.Values["panini_save"] = JsonSerializer.Serialize(fifa.GetSaveData());
        var list = await service.ListAsync();
        Assert.Single(list.Rows, r => r.Valid);
        var file = await service.ExportAsync(list, [F.Id], false);
        var preview = await service.PreviewAsync(file);
        Assert.False(js.Values.ContainsKey(First));
        await service.RestoreAsync(preview, [F.Id], false, false);
        Assert.Equal(legacy, js.Values["panini_save"]);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("empty")]
    [InlineData("type")]
    [InlineData("version")]
    [InlineData("theme")]
    [InlineData("view")]
    [InlineData("size")]
    [InlineData("depth")]
    public async Task BadEnvelope(string kind)
    {
        var root = JsonNode.Parse(await Export(true))!;
        var rows = root["Albums"]!.AsArray();
        switch (kind)
        {
            case "duplicate": rows[1]!["AlbumId"] = F.Id; break;
            case "empty": rows.Clear(); break;
            case "type": root["FileType"] = "unknown"; break;
            case "version": root["Version"] = 2; break;
            case "theme": root["Appearance"]!["Theme"] = "bad"; break;
            case "view": root["Appearance"]!["View"] = "bad"; break;
        }
        var invalid = kind switch
        {
            "size" => new string('a', MultiAlbumBackupService.Limit + 1),
            "depth" => new string('[', 30) + new string(']', 30),
            _ => root.ToJsonString()
        };
        await Assert.ThrowsAsync<InvalidDataException>(() => service.PreviewAsync(invalid));
        Assert.Equal(0, js.Writes);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("version")]
    [InlineData("overflow")]
    [InlineData("size")]
    public async Task InvalidRowIsVisibleButUnselectable(string kind)
    {
        var file = JsonNode.Parse(await Export())!;
        var row = file["Albums"]![1]!;
        if (kind == "unknown") row["AlbumId"] = "future";
        if (kind == "version") row["SchemaVersion"] = 400;
        if (kind == "overflow") row["Data"]!["Duplicates"]!["42"] = long.MaxValue;
        if (kind == "size") row["Data"]!["Ignored"] = new JsonArray(new string('a', AlbumStorageService.BackupLimit));
        var p = await service.PreviewAsync(file.ToJsonString());
        Assert.False(p.Rows[1].Valid);
        Assert.NotNull(p.Rows[1].Error);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.RestoreAsync(p, [p.Rows[1].Id], false, false));
        await service.RestoreAsync(p, [F.Id], false, false);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task RollbackRestoresExactValuesOrAbsence(int failAt, bool missing)
    {
        var p = await Changed();
        if (missing)
        {
            js.Values.Remove(First);
            p = await service.PreviewAsync(JsonForBoth());
        }
        var before = new Dictionary<string, string>(js.Values);
        js.FailAt = failAt;
        await Assert.ThrowsAsync<InvalidDataException>(() => service.RestoreAsync(p, Both, false, false));
        Assert.Equal(before, js.Values);
        Assert.Null(service.LockReason);
    }

    private static string JsonForBoth() => JsonSerializer.Serialize(new
    {
        FileType = "panini-multi-album", Version = 1, CreatedAt = DateTimeOffset.UtcNow,
        Albums = new[] { JsonNode.Parse(Sample(F, "ABC1")), JsonNode.Parse(Sample(E, "42")) }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IncompleteRollbackLocksAndPreservesRecovery(bool concurrent)
    {
        var p = await Changed();
        var original = js.Values[First];
        js.FailAt = 2;
        js.Concurrent = concurrent;
        js.FailRollback = !concurrent;
        await Assert.ThrowsAsync<InvalidDataException>(() => service.RestoreAsync(p, Both, false, false));
        Assert.NotNull(service.LockReason);
        Assert.False(storage.CanEdit(F));
        Assert.Contains("DIFFERENT", service.Recovery);
        if (concurrent) Assert.Equal("newer", js.Values[First]);
        Assert.NotEqual(original, js.Values[First]);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("stale")]
    [InlineData("twice")]
    public async Task GuardRestore(string action)
    {
        var p = await Changed();
        if (action == "cancel") p.Cancel();
        if (action == "stale") js.Values[Second] = "newer";
        if (action == "twice") await service.RestoreAsync(p, Both, false, false);
        var count = js.Writes;
        await Assert.ThrowsAsync<InvalidDataException>(() => service.RestoreAsync(p, Both, false, false));
        Assert.Equal(count, js.Writes);
    }

    [Fact]
    public async Task PreferenceFailureIsSeparate()
    {
        var p = await Changed(true);
        js.FailPrefs = true;
        var result = await service.RestoreAsync(p, Both, true, true);
        Assert.NotNull(result.PreferenceError);
        Assert.Equal(Sample(F, "ABC1"), js.Values[First]);
        Assert.Equal(Sample(E, "42"), js.Values[Second]);
    }

    [Fact]
    public async Task EarlierExternalChangeBlocksOnlyTheStaleEditor()
    {
        await storage.LoadAsync(F);
        var file = await Export();
        js.Values[First] = Sample(F, "EXTERNAL");
        var p = await service.PreviewAsync(file, F.Id);
        Assert.False(p.Rows[0].Valid);
        Assert.True(p.Rows[1].Valid);
        Assert.False((await service.ListAsync(F.Id)).Rows[0].Valid);
        Assert.Equal(0, js.Writes);
    }

    [Fact]
    public async Task RelabelledCanonicalAlbumAndBrokenStorageAreVisible()
    {
        js.Values.Remove(Second);
        await new AlbumCatalogService(storage).OpenAsync(E.Id);
        var file = JsonNode.Parse(await Export())!;
        var rows = file["Albums"]!.AsArray();
        rows[0]!["Data"] = rows[1]!["Data"]!.DeepClone();
        rows[0]!["SchemaVersion"] = 3;
        var p = await service.PreviewAsync(file.ToJsonString());
        Assert.False(p.Rows[0].Valid);
        Assert.True(p.Rows[1].Valid);
        js.Values[First] = "{";
        Assert.NotNull((await service.ListAsync()).Rows[0].Error);
    }

    [Fact]
    public async Task OnlyValidStoredPreferencesAreExported()
    {
        js.Values["panini_theme"] = "alien";
        js.Values["panini_collection_view"] = "alien";
        Assert.DoesNotContain("Appearance", await Export(true));
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await service.ExportAsync(await service.ListAsync(), [], false));
    }

    private sealed class Store : IJSRuntime
    {
        public readonly Dictionary<string,string> Values = new();
        public int Writes, FailAt;
        public bool FailPrefs, Concurrent, FailRollback;
        public ValueTask<T> InvokeAsync<T>(string id, CancellationToken token, object?[]? args) => InvokeAsync<T>(id, args);
        public ValueTask<T> InvokeAsync<T>(string id, object?[]? args)
        {
            var key = (string)args![0]!;
            var current = Values.GetValueOrDefault(key);
            if (id == "localStorage.getItem") return ValueTask.FromResult((T)(object)current!);
            if (id == "paniniTheme.select" || id == "localStorage.setItem")
            {
                if (FailPrefs) throw new JSException("quota");
                if (id == "paniniTheme.select")
                {
                    Values["panini_theme"] = key;
                    return ValueTask.FromResult((T)(object)true);
                }
                Values[key] = (string)args[1]!;
                return ValueTask.FromResult(default(T)!);
            }
            if (current != (string?)args[1]) return ValueTask.FromResult((T)(object)false);
            if (++Writes == FailAt || (FailRollback && Writes > FailAt))
            {
                if (Concurrent) Values[First] = "newer";
                throw new JSException("quota");
            }
            if (id == "paniniRemoveIfCurrent") Values.Remove(key);
            else Values[key] = (string)args[2]!;
            return ValueTask.FromResult((T)(object)true);
        }
    }
}
