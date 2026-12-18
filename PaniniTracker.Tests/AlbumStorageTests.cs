using Microsoft.JSInterop;
using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using PaniniTracker.Web.Services;
using System.Text.Json;
using Xunit;

namespace PaniniTracker.Tests;

public partial class AlbumStorageTests
{
    private const string Old = "panini_save";
    private const string Key = "panini_save_fifa-world-cup-2026";
    private static readonly AlbumDefinition Fifa = AlbumDefinition.Fifa;
    private static readonly AlbumDefinition Other = new("test-only", "Synthetic");
    private readonly MemoryJs js = new();
    private AlbumStorageService Open() => new(new BrowserStorageService(js));
    private static Task<bool> NoPrompt() => throw new InvalidOperationException("Unexpected prompt");

    private static SaveData Sample(string code) => new()
    {
        All = [code], Owned = [code], Pages = new() { [code] = 1 }
    };

    private static string Legacy()
    {
        var c = new CollectionService();
        c.ImportAlbumList(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "PANINI_FIFA2026_ALBUM_LIST.txt")));
        c.AddOwnedCodes("ARG1 MEX2 FWC3 XYZ99");
        c.AddOwnedCodes("ARG1 MEX2");
        return JsonSerializer.Serialize(c.GetSaveData());
    }

    [Fact]
    public async Task AlbumsRemainIndependentEvenWithSharedCodes()
    {
        var storage = Open();
        Assert.Null(await storage.LoadAsync(Fifa));
        Assert.Null(await storage.LoadAsync(Other));
        var one = Sample("ARG1");
        await storage.SaveAsync(Fifa, one);
        one.Owned.Clear();
        await storage.SaveAsync(Other, one);
        Assert.Contains("panini_save_test-only", js.Items.Keys);
        Assert.Equal("ARG1", Assert.Single((await Open().LoadAsync(Fifa))!.Owned));
        Assert.Empty((await Open().LoadAsync(Other))!.Owned);
        Assert.DoesNotContain(Old, js.Items.Keys);
    }

    [Fact]
    public async Task MigrationPreservesEveryFieldAndIsIdempotent()
    {
        var raw = js.Items[Old] = Legacy();
        var storage = Open();
        Assert.Null(await storage.LoadAsync(Other));
        Assert.Single(js.Items);
        Assert.Equal(raw, JsonSerializer.Serialize(await storage.LoadAsync(Fifa)));
        var saved = JsonSerializer.Deserialize<AlbumSaveData>(js.Items[Key])!;
        Assert.Equal("fifa-world-cup-2026", saved.AlbumId);
        Assert.Equal(2, saved.SchemaVersion);
        Assert.Equal(raw, JsonSerializer.Serialize(saved.Data));
        Assert.Equal(raw, JsonSerializer.Serialize(await Open().LoadAsync(Fifa)));
        Assert.Equal(raw, js.Items[Old]);
        Assert.Equal(1, js.Writes);
    }

    [Fact]
    public async Task ExistingSaveAlwaysWinsOverLegacy()
    {
        js.Items[Old] = Legacy();
        var newer = js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, Sample("ARG2"));
        Assert.Equal("ARG2", Assert.Single((await Open().LoadAsync(Fifa))!.Owned));
        Assert.Equal(newer, js.Items[Key]);
        Assert.Equal(0, js.Writes);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("""{"All":["ABC1"],"Owned":[],"Ignored":[],"Pages":{"ABC1":1}}""")]
    public async Task UnsafeLegacyBlocksWrites(string raw)
    {
        js.Items[Old] = raw;
        var storage = Open();
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.LoadAsync(Fifa));
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.SaveAsync(Fifa, new()));
        Assert.Equal(raw, js.Items[Old]);
        Assert.Single(js.Items);
    }

    [Fact]
    public async Task DamagedNewSaveCannotBeReplacedByMigrationOrEmptySave()
    {
        js.Items[Old] = Legacy();
        js.Items[Key] = "{";
        var storage = Open();
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.LoadAsync(Fifa));
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.SaveAsync(Fifa, new()));
        Assert.Equal("{", js.Items[Key]);
        Assert.Equal(0, js.Writes);
    }

    [Fact]
    public async Task FailedMigrationCanRetryWithoutChangingLegacy()
    {
        var raw = js.Items[Old] = Legacy();
        js.Fail = true;
        var storage = Open();
        await Assert.ThrowsAsync<JSException>(() => storage.LoadAsync(Fifa));
        Assert.Single(js.Items);
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.SaveAsync(Fifa, new()));
        js.Fail = false;
        Assert.Equal(raw, JsonSerializer.Serialize(await storage.LoadAsync(Fifa)));
        Assert.Equal(raw, js.Items[Old]);
    }

    [Fact]
    public async Task FailedVerificationBlocksSubsequentWrites()
    {
        var raw = js.Items[Old] = Legacy();
        js.Mismatch = true;
        var storage = Open();
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.LoadAsync(Fifa));
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.SaveAsync(Fifa, new()));
        Assert.Equal(raw, js.Items[Old]);
    }

    [Fact]
    public async Task OldAndNewBackupsRequireConfirmationForReplacement()
    {
        var storage = Open();
        await storage.LoadAsync(Fifa);
        var raw = Legacy();
        Assert.Equal(raw, JsonSerializer.Serialize(await storage.ImportBackupAsync(Fifa, raw, NoPrompt)));
        var before = js.Items[Key];
        var backup = AlbumStorageService.ExportBackup(Fifa, Sample("ARG3"));
        Assert.Null(await storage.ImportBackupAsync(Fifa, backup, () => Task.FromResult(false)));
        Assert.Equal(before, js.Items[Key]);
        var prompted = false;
        await storage.ImportBackupAsync(Fifa, backup, () => Task.FromResult(prompted = true));
        Assert.True(prompted);
        Assert.Equal(backup, js.Items[Key]);
    }

    [Fact]
    public async Task ForeignUnknownAndMalformedBackupsDoNotReplaceCollection()
    {
        js.Items[Old] = Legacy();
        var storage = Open();
        await storage.LoadAsync(Fifa);
        var before = js.Items[Key];
        foreach (var json in new[] { "{", "{}", JsonSerializer.Serialize(Sample("ABC1")),
            AlbumStorageService.ExportBackup(Other, Sample("ARG1")),
            JsonSerializer.Serialize(new AlbumSaveData(Fifa.Id, 999, Sample("ARG1"))) })
            await Assert.ThrowsAsync<InvalidDataException>(() => storage.ImportBackupAsync(Fifa, json, NoPrompt));
        await storage.LoadAsync(Other);
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ImportBackupAsync(Other, Legacy(), NoPrompt));
        Assert.Equal(before, js.Items[Key]);
        Assert.Equal(1, js.Writes);
    }

    [Fact]
    public async Task FailedWriteRestoresUnmodifiedSnapshot()
    {
        js.Items[Old] = Legacy();
        var storage = Open();
        var data = (await storage.LoadAsync(Fifa))!;
        var before = js.Items[Key];
        data.Pages.Clear();
        js.Fail = true;
        await Assert.ThrowsAsync<JSException>(() => storage.SaveAsync(Fifa, data));
        Assert.True(storage.TryRestoreSnapshot(Fifa, out var previous));
        Assert.Equal(991, previous.Pages.Count);
        Assert.Equal(before, js.Items[Key]);
    }

    [Fact]
    public async Task StaleSessionCannotOverwriteNewerSave()
    {
        var storage = Open();
        await storage.LoadAsync(Fifa);
        var newer = js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, Sample("ARG1"));
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.SaveAsync(Fifa, new()));
        Assert.Equal(newer, js.Items[Key]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingDuplicateCountsAreOnlyAllowedForLegacy(bool legacy)
    {
        var storage = Open();
        await storage.LoadAsync(Fifa);
        var root = System.Text.Json.Nodes.JsonNode.Parse(Legacy())!;
        root.AsObject().Remove("Duplicates");
        if (legacy)
        {
            var data = await storage.ImportBackupAsync(Fifa, root.ToJsonString(), NoPrompt);
            Assert.Empty(data!.Duplicates);
        }
        else
        {
            var json = JsonSerializer.Serialize(new { AlbumId = Fifa.Id, SchemaVersion = 2, Data = root });
            await Assert.ThrowsAsync<InvalidDataException>(() => storage.ImportBackupAsync(Fifa, json, NoPrompt));
            Assert.Empty(js.Items);
        }
    }

    [Fact]
    public async Task MetadataSurvivesStorageAndBackupWithoutChangingPlainSaves()
    {
        var c = new CollectionService(Other);
        c.ImportAlbumList("4 | 001-003 | Group A | Special");
        var storage = Open();
        await storage.LoadAsync(Other);
        await storage.SaveAsync(Other, c.GetSaveData());
        var saved = (await Open().LoadAsync(Other))!;
        var backup = AlbumStorageService.ExportBackup(Other, saved);
        Assert.Equal(3, JsonSerializer.Deserialize<AlbumSaveData>(backup)!.SchemaVersion);
        c.LoadData((await storage.ImportBackupAsync(Other, backup, () => Task.FromResult(true)))!);
        Assert.Equal("Special", c.Metadata["003"].Category);
        Assert.Equal("Group A", Assert.Single(c.GetGroupStats()).Group);
        Assert.Equal(2, JsonSerializer.Deserialize<AlbumSaveData>(
            AlbumStorageService.ExportBackup(Other, Sample("A1")))!.SchemaVersion);
    }

    [Theory]
    [InlineData(2, "A1")]
    [InlineData(3, "missing")]
    [InlineData(3, null)]
    public async Task InvalidMetadataOrVersionDoesNotOverwrite(int version, string? code)
    {
        var storage = Open();
        await storage.LoadAsync(Other);
        var original = Sample("A1");
        await storage.SaveAsync(Other, original);
        var before = js.Items["panini_save_test-only"];
        if (code != null) original.Metadata = new() { [code] = new("A", null) };
        var json = JsonSerializer.Serialize(new AlbumSaveData(Other.Id, version, original));
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ImportBackupAsync(Other, json, NoPrompt));
        Assert.Equal(before, js.Items["panini_save_test-only"]);
    }

    [Fact]
    public void CatalogProvidesBothPlayableAlbums()
    {
        var catalog = new AlbumCatalogService(Open());
        Assert.Equal(2, catalog.Albums.Select(a => a.Id).Distinct().Count());
        Assert.Same(Fifa, catalog.Find(Fifa.Id));
        Assert.All(catalog.Albums, a => Assert.True(a.IsAvailable));
        Assert.NotNull(Fifa.ListResource);
        Assert.NotNull(catalog.Find("euroleague-2026-2027")!.ListResource);
        Assert.Null(catalog.Find(null));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("unavailable")]
    public async Task UnavailableRoutesDoNotTouchStorage(string id)
    {
        var catalog = new AlbumCatalogService(Open())
        {
            Albums = [Fifa, new AlbumDefinition("unavailable", "Test", IsAvailable: false)]
        };
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.OpenAsync(id));
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.PreviewAsync(id));
        Assert.Empty(js.Items);
    }

    [Fact]
    public async Task DashboardDoesNotInitializeUntilFirstOpen()
    {
        var catalog = new AlbumCatalogService(Open());
        var summary = await catalog.PreviewAsync(Fifa.Id);
        Assert.Equal((0, 991), (summary.Owned, summary.Total));
        Assert.Empty(js.Items);
        var first = await catalog.OpenAsync(Fifa.Id);
        Assert.Equal(991, first.AllStickers.Count);
        Assert.Equal(82, first.StickerPages["ARG1"]);
        Assert.Contains(Key, js.Items.Keys);
        await catalog.OpenAsync(Fifa.Id);
        Assert.Equal(1, js.Writes);
    }

    [Fact]
    public async Task PreviewReadsLegacyButOnlyOpeningMigratesIt()
    {
        var raw = js.Items[Old] = Legacy();
        var catalog = new AlbumCatalogService(Open());
        Assert.Equal(3, (await catalog.PreviewAsync(Fifa.Id)).Owned);
        Assert.Equal(0, js.Writes);
        var opened = await catalog.OpenAsync(Fifa.Id);
        Assert.Equal(raw, JsonSerializer.Serialize(opened.GetSaveData()));
        Assert.Equal(raw, js.Items[Old]);
        Assert.Equal(1, js.Writes);
    }

    [Fact]
    public async Task ExistingCustomListAndUnsavedStateAreIsolatedAcrossNavigation()
    {
        var raw = js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, Sample("X1"));
        var catalog = new AlbumCatalogService(Open());
        var first = await catalog.OpenAsync(Fifa.Id);
        first.RemoveOwnedCode("X1");
        first.ImportDuplicates("X1");
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.OpenAsync("unknown"));
        var summary = await catalog.PreviewAsync(Fifa.Id);
        Assert.Equal((1, 1, 100d), (summary.Owned, summary.Total, summary.CompletionPercentage));
        var next = await catalog.OpenAsync(Fifa.Id);
        Assert.NotSame(first, next);
        Assert.Equal("X1", Assert.Single(next.OwnedStickers));
        Assert.Empty(next.DuplicateStickers);
        Assert.Equal(raw, js.Items[Key]);
        Assert.Equal(0, js.Writes);
    }

    [Theory]
    [InlineData(Old)]
    [InlineData(Key)]
    public async Task LoadFailureNeverTriggersDefaultInitialization(string key)
    {
        js.Items[key] = "{";
        var catalog = new AlbumCatalogService(Open());
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.PreviewAsync(Fifa.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.OpenAsync(Fifa.Id));
        Assert.Equal(0, js.Writes);
        Assert.Single(js.Items);
        Assert.Equal("{", js.Items[key]);
    }

    [Fact]
    public async Task DashboardCannotRefreshTheEditorsWriteSnapshot()
    {
        var storage = Open();
        var catalog = new AlbumCatalogService(storage);
        var editor = await catalog.OpenAsync(Fifa.Id);
        var newer = js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, Sample("X1"));
        Assert.Equal(1, (await catalog.PreviewAsync(Fifa.Id)).Owned);
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.SaveAsync(Fifa, editor.GetSaveData()));
        Assert.Equal(newer, js.Items[Key]);
    }

    [Fact]
    public async Task FailedFirstSaveDoesNotReturnAnEditableCollection()
    {
        var catalog = new AlbumCatalogService(Open());
        js.Fail = true;
        await Assert.ThrowsAsync<JSException>(() => catalog.OpenAsync(Fifa.Id));
        Assert.Empty(js.Items);
    }

    [Fact]
    public async Task EuroLeagueSwitchRestoreAndCrossAlbumProtection()
    {
        var euro = AlbumDefinition.EuroLeague;
        var storage = Open();
        var catalog = new AlbumCatalogService(storage);
        var c = await catalog.OpenAsync(euro.Id);
        Assert.Equal(468, c.GetSummary().Total);
        c.AddOwnedCodes("243 S243 SR243");
        c.AddOwnedCodes("s243");
        await storage.SaveAsync(euro, c.GetSaveData());
        var backup = AlbumStorageService.ExportBackup(euro, c.GetSaveData());
        Assert.Equal(backup, js.Items["panini_save_euroleague-2026-2027"]);
        var fifa = await catalog.OpenAsync(Fifa.Id);
        Assert.Empty(fifa.OwnedStickers);
        fifa.AddOwnedCodes("ARG1");
        await storage.SaveAsync(Fifa, fifa.GetSaveData());
        var original = js.Items[Key];
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ImportBackupAsync(Fifa, backup, NoPrompt));
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.ImportBackupAsync(euro, original, NoPrompt));
        Assert.Equal(3, (await catalog.OpenAsync(euro.Id)).OwnedStickers.Count);
        c.AddOwnedCodes("1-468");
        await storage.SaveAsync(euro, c.GetSaveData());
        Assert.Equal(100d, (await catalog.PreviewAsync(euro.Id)).CompletionPercentage);
        await storage.ImportBackupAsync(euro, backup, () => Task.FromResult(true));
        var restored = await new AlbumCatalogService(Open()).OpenAsync(euro.Id);
        Assert.Equal(1, restored.GetSummary().Owned);
        Assert.Equal(2, restored.GetExtraSummary().Owned);
        Assert.Equal(1, restored.DuplicateStickers["S243"]);
        Assert.Equal("Rare", restored.CategoryOf("S243"));
        Assert.Equal(29, restored.StickerPages["243"]);
        Assert.Equal(original, js.Items[Key]);
    }

    private static SaveData FifaFixture(int count)
    {
        var data = JsonSerializer.Deserialize<SaveData>(Legacy())!;
        if (count == 979)
        {
            data.All.RemoveAll(code => code.StartsWith("COC"));
            for (var i = 1; i <= 12; i++) data.Pages.Remove("COC" + i);
            data.Ignored.Add("COC3");
        }
        else data.Duplicates["COC3"] = 4;
        data.All.Reverse();
        data.Owned = [.. data.All];
        return data;
    }

    private static void AssertFifaPreserved(SaveData source, SaveData actual)
    {
        Assert.Equal(991, actual.All.Distinct().Count());
        Assert.Equal(991, actual.All.Count);
        Assert.Equal(991, actual.Pages.Count);
        Assert.Equal(source.Owned, actual.Owned);
        Assert.Equal(source.Ignored, actual.Ignored);
        Assert.Equal(source.Duplicates, actual.Duplicates);
        foreach (var (code, page) in source.Pages)
            Assert.Equal(page, actual.Pages[code]);
        for (int i = 1; i <= 12; i++)
            Assert.Equal(112, actual.Pages["COC" + i]);
    }

    [Theory]
    [InlineData(979, true)]
    [InlineData(991, true)]
    [InlineData(979, false)]
    [InlineData(991, false)]
    public async Task BothFifaLayoutsAreReadOnlyOnPreviewAndIdempotentOnOpen(int count, bool legacy)
    {
        var source = FifaFixture(count);
        var raw = js.Items[legacy ? Old : Key] = legacy
            ? JsonSerializer.Serialize(source) : AlbumStorageService.ExportBackup(Fifa, source);
        var catalog = new AlbumCatalogService(Open());
        var preview = await catalog.PreviewAsync(Fifa.Id);
        Assert.Equal((991, count), (preview.Total, preview.Owned));
        Assert.Equal(0, js.Writes);
        var c = await catalog.OpenAsync(Fifa.Id);
        AssertFifaPreserved(source, c.GetSaveData());
        Assert.Equal(count == 979 ? 0 : 12, c.GetCategorySummary("Coca-Cola").Owned);
        AssertFifaPreserved(source, (await Open().LoadAsync(Fifa))!);
        Assert.Equal(legacy || count == 979 ? 1 : 0, js.Writes);
        if (legacy) Assert.Equal(raw, js.Items[Old]);
    }

    [Theory]
    [InlineData(979)]
    [InlineData(991)]
    public async Task RestoreOldFifaBackupsPreservesInventoryAndRequiresApproval(int count)
    {
        var source = FifaFixture(count);
        var storage = Open();
        await new AlbumCatalogService(storage).OpenAsync(Fifa.Id);
        var original = js.Items[Key];
        var json = JsonSerializer.Serialize(source);
        Assert.Null(await storage.ImportBackupAsync(Fifa, json, () => Task.FromResult(false)));
        Assert.Equal(original, js.Items[Key]);
        AssertFifaPreserved(source, (await storage.ImportBackupAsync(Fifa, json, () => Task.FromResult(true)))!);
        AssertFifaPreserved(source, (await Open().LoadAsync(Fifa))!);
    }

    [Theory]
    [InlineData(979)]
    [InlineData(991)]
    public async Task CustomPagesAreNotReplacedOrMisidentified(int count)
    {
        var data = FifaFixture(count);
        data.Pages["ARG1"] = 400;
        var legacy = js.Items[Old] = JsonSerializer.Serialize(data);
        await Assert.ThrowsAsync<InvalidDataException>(() => Open().LoadAsync(Fifa));
        Assert.Equal(legacy, js.Items[Old]);
        var tagged = js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, data);
        var loaded = await new AlbumCatalogService(Open()).OpenAsync(Fifa.Id);
        Assert.Equal(count, loaded.AllStickers.Count);
        Assert.Equal(400, loaded.StickerPages["ARG1"]);
        Assert.Equal(tagged, js.Items[Key]);
        Assert.Equal(0, js.Writes);
    }

    [Fact]
    public async Task CustomLabelsPreventAutomaticExpansion()
    {
        var data = FifaFixture(979);
        data.Metadata = new() { ["ARG1"] = new("Custom", null) };
        var tagged = js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, data);
        Assert.Equal(979, (await Open().LoadAsync(Fifa))!.All.Count);
        Assert.Equal(tagged, js.Items[Key]);
        Assert.Equal(0, js.Writes);
    }

    [Fact]
    public async Task FailedExpansionLeavesOriginalTaggedSaveIntact()
    {
        var raw = js.Items[Key] = AlbumStorageService.ExportBackup(Fifa, FifaFixture(979));
        js.Fail = true;
        await Assert.ThrowsAsync<JSException>(() => Open().LoadAsync(Fifa));
        Assert.Equal(raw, js.Items[Key]);
    }

    [Fact]
    public async Task LegacyCopiesSurviveEditReloadAndViewChanges()
    {
        var storage = Open();
        js.Items[Old] = Legacy();
        var c = new CollectionService();
        c.LoadData((await storage.LoadAsync(Fifa))!);
        Assert.Equal(2, c.GetQuantity("ARG1"));
        Assert.True(c.ChangeQuantity("ARG1", 1));
        await storage.SaveAsync(Fifa, c.GetSaveData());
        var raw = js.Items[Key];
        var view = new CollectionViewPreference(js);
        Assert.False(await view.IsGridAsync());
        await view.SaveAsync(true);
        Assert.True(await new CollectionViewPreference(js).IsGridAsync());
        await view.SaveAsync(false);
        Assert.Equal("list", js.Items["panini_collection_view"]);
        Assert.Equal(raw, js.Items[Key]);
        var restored = new CollectionService();
        restored.LoadData((await Open().LoadAsync(Fifa))!);
        Assert.Equal(3, restored.GetQuantity("ARG1"));
        Assert.Contains("XYZ99", restored.IgnoredCodes);
    }

    private sealed class MemoryJs : IJSRuntime
    {
        public Dictionary<string, string> Items { get; } = new();
        public bool Fail, Mismatch, FailNextRead;
        public int Writes;

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args)
            => InvokeAsync<T>(identifier, args);

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
        {
            var key = (string)args![0]!;
            var current = Items.GetValueOrDefault(key);
            if (identifier == "localStorage.getItem" && FailNextRead)
            {
                FailNextRead = false;
                throw new JSException("Read unavailable");
            }
            if (identifier == "localStorage.getItem")
                return ValueTask.FromResult((T)(object)(Mismatch && Writes > 0 ? "{}" : current)!);
            if (identifier == "localStorage.setItem")
            {
                Items[key] = (string)args[1]!;
                return ValueTask.FromResult(default(T)!);
            }
            Assert.Equal("paniniTryWrite", identifier);
            if (Fail) throw new JSException("Quota exceeded");
            var matched = current == (string?)args[1];
            if (matched)
            {
                Items[key] = (string)args[2]!;
                Writes++;
            }
            return ValueTask.FromResult((T)(object)matched);
        }
    }
}
