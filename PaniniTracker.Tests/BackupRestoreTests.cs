using System.Text.Json;
using System.Text.Json.Nodes;
using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using PaniniTracker.Web.Services;
using Xunit;

namespace PaniniTracker.Tests;

public partial class AlbumStorageTests
{
    private async Task<(AlbumStorageService Storage, CollectionService Current)> StartRestore()
    {
        var storage = Open();
        var current = await new AlbumCatalogService(storage).OpenAsync(Fifa.Id);
        current.AddOwnedCodes("ARG1 UNKNOWN");
        current.AddOwnedCodes("ARG1");
        await storage.SaveAsync(Fifa, current.GetSaveData());
        return (storage, current);
    }

    [Theory]
    [InlineData(979, true)]
    [InlineData(991, false)]
    public async Task LegacyPreviewMigratesOnlyInMemory(int count, bool expanded)
    {
        var (storage, current) = await StartRestore();
        var source = JsonNode.Parse(JsonSerializer.Serialize(FifaFixture(count)))!.AsObject();
        if (expanded) source.Remove("Duplicates");
        else source["Duplicates"] = null;
        js.Items[Old] = source.ToJsonString();
        var before = js.Items[Key];
        var preview = storage.PrepareBackup(Fifa, current, js.Items[Old], "legacy.json");
        Assert.Equal(expanded, preview.Expanded);
        Assert.Null(preview.Version);
        Assert.Equal("991", preview.Metrics[0].Incoming);
        Assert.Equal(before, js.Items[Key]);
        Assert.Single(current.OwnedStickers);
        var restored = await storage.RestoreAsync(Fifa, current, preview);
        Assert.Equal(991, restored.All.Count);
        Assert.Empty(restored.Duplicates);
        Assert.Equal(source.ToJsonString(), js.Items[Old]);
    }

    [Fact]
    public async Task UnverifiableWriteLocksFurtherEditing()
    {
        var (storage, current) = await StartRestore();
        var p = storage.PrepareBackup(Fifa, current, Legacy(), "old.json");
        js.Mismatch = true;
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.RestoreAsync(Fifa, current, p));
        Assert.False(storage.CanEdit(Fifa));
        Assert.Equal(2, current.GetQuantity("ARG1"));
    }

    [Fact]
    public async Task CustomPageZeroAndLooseDuplicatesMatchExistingRules()
    {
        var (storage, current) = await StartRestore();
        var custom = new CollectionService();
        custom.ImportAlbumList("0 | ABC1");
        custom.DuplicateStickers["LOOSE"] = 3; // Historical record outside the custom list.
        var json = AlbumStorageService.ExportBackup(Fifa, custom.GetSaveData());
        var preview = storage.PrepareBackup(Fifa, current, json, "custom.json");
        Assert.Equal("2", preview.Metrics[6].Incoming);
        Assert.Equal("1", preview.Metrics[7].Incoming);
        Assert.Equal(json, AlbumStorageService.ExportBackup(Fifa, await storage.RestoreAsync(Fifa, current, preview)));
    }

    [Fact]
    public async Task EqualTotalsStillWarnAndCancelDoesNotWrite()
    {
        var (storage, current) = await StartRestore();
        var data = current.GetSaveData();
        data.Owned = ["MEX1"];
        data.Duplicates.Clear();
        data.Ignored.Clear();
        var writes = js.Writes;
        var preview = storage.PrepareBackup(Fifa, current, AlbumStorageService.ExportBackup(Fifa, data), "new.json");
        Assert.Equal(preview.Metrics[1].Current, preview.Metrics[1].Incoming);
        Assert.Contains(preview.Warnings, w => w.Details.Contains("ARG1"));
        Assert.Contains(preview.Warnings, w => w.Details.Contains("ARG1 · 2 → 0"));
        Assert.Contains(preview.Warnings, w => w.Details.Contains("ARG1 · 1 → 0"));
        Assert.Contains(preview.Warnings, w => w.Details.Contains("UNKNOWN"));
        preview.Cancel();
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.RestoreAsync(Fifa, current, preview));
        Assert.Equal(writes, js.Writes);
        Assert.Equal(2, current.GetQuantity("ARG1"));
    }

    [Fact]
    public async Task EuroRoundTripPreservesExtrasAndOtherAlbum()
    {
        var (storage, fifa) = await StartRestore();
        var before = js.Items[Key];
        var euro = AlbumDefinition.EuroLeague;
        var active = await new AlbumCatalogService(storage).OpenAsync(euro.Id);
        var incoming = new CollectionService(euro);
        incoming.LoadData(active.GetSaveData());
        incoming.AddOwnedCodes("1 S233 SR234 UNKNOWN");
        incoming.ChangeQuantity("S233", 1);
        var json = AlbumStorageService.ExportBackup(euro, incoming.GetSaveData());
        Assert.Throws<InvalidDataException>(() => storage.PrepareBackup(Fifa, fifa, json, "foreign"));
        Assert.Throws<InvalidDataException>(() => storage.PrepareBackup(euro, active, Legacy(), "old"));
        var p = storage.PrepareBackup(euro, active, json, "euro");
        Assert.Equal(3, p.Version);
        Assert.Equal("468", p.Metrics[0].Incoming);
        Assert.Equal("1", p.Metrics[1].Incoming);
        Assert.Equal("2", p.Metrics[9].Incoming);
        Assert.Equal("38", p.Metrics[10].Incoming);
        Assert.Equal("1", p.Metrics[11].Incoming);
        Assert.Equal("1", p.Metrics[12].Incoming);
        var result = await storage.RestoreAsync(euro, active, p);
        Assert.Equal(json, AlbumStorageService.ExportBackup(euro, result));
        Assert.Equal(before, js.Items[Key]);
    }

    [Fact]
    public async Task CustomAndHistoricalCopiesSurviveOnlyOneConfirmation()
    {
        var (storage, current) = await StartRestore();
        var data = Sample("CUSTOM1");
        data.Duplicates["OUTSIDE"] = 3;
        data.Ignored.Add("OLD");
        var json = AlbumStorageService.ExportBackup(Fifa, data);
        var preview = storage.PrepareBackup(Fifa, current, json, "file");
        Assert.False(preview.Expanded);
        Assert.Contains(preview.Warnings, w => w.Details.Contains("OUTSIDE"));
        var writes = js.Writes;
        var first = storage.RestoreAsync(Fifa, current, preview);
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.RestoreAsync(Fifa, current, preview));
        Assert.Equal("OLD", Assert.Single((await first).Ignored));
        Assert.Equal(json, js.Items[Key]);
        Assert.Equal(writes + 1, js.Writes);
    }

    [Theory]
    [InlineData("quota")]
    [InlineData("readback")]
    [InlineData("external")]
    [InlineData("memory")]
    [InlineData("album")]
    public async Task FailuresNeverReplaceActiveData(string scenario)
    {
        var (storage, current) = await StartRestore();
        var p = storage.PrepareBackup(Fifa, current, Legacy(), "legacy");
        if (scenario == "memory") current.ChangeQuantity("ARG1", 1);
        if (scenario == "external") js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, Sample("OTHER"));
        js.Fail = scenario == "quota";
        js.FailNextRead = scenario == "readback";
        var before = js.Items[Key];
        var memory = JsonSerializer.Serialize(current.GetSaveData());
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            storage.RestoreAsync(scenario == "album" ? AlbumDefinition.EuroLeague : Fifa, current, p));
        Assert.Equal(before, js.Items[Key]);
        Assert.Equal(memory, JsonSerializer.Serialize(current.GetSaveData()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("negative")]
    [InlineData("overflow")]
    [InlineData("sum")]
    [InlineData("wrong-type")]
    [InlineData("future")]
    [InlineData("unknown")]
    [InlineData("owned")]
    [InlineData("page")]
    [InlineData("depth")]
    [InlineData("size")]
    [InlineData("duplicate")]
    public async Task InvalidInputNeverWrites(string kind)
    {
        var (storage, current) = await StartRestore();
        var raw = js.Items[Key];
        var root = JsonNode.Parse(raw)!;
        var data = root["Data"]!;
        var json = kind switch
        {
            "depth" => new string('[', 20) + new string(']', 20),
            "size" => new string('x', AlbumStorageService.BackupLimit + 1),
            "duplicate" => raw.Replace("\"Data\":", "\"Data\":{},\"Data\":"),
            _ => kind
        };
        switch (kind)
        {
            case "negative": data["Duplicates"]!["ARG1"] = -1; break;
            case "overflow": data["Duplicates"]!["ARG1"] = 2147483648L; break;
            case "sum": data["Duplicates"]!["ARG2"] = int.MaxValue; break;
            case "wrong-type": data["Duplicates"]!["ARG1"] = "2"; break;
            case "future": root["SchemaVersion"] = 99; break;
            case "unknown": root["AlbumId"] = "unknown"; break;
            case "owned": data["Owned"] = new JsonArray("UNKNOWN"); break;
            case "page": data["Pages"]!["UNKNOWN"] = 1; break;
        }
        if (json == kind && kind.Length > 2) json = root.ToJsonString();
        Assert.Throws<InvalidDataException>(() => storage.PrepareBackup(Fifa, current, json, "file.json"));
        Assert.Equal(raw, js.Items[Key]);
    }
}
