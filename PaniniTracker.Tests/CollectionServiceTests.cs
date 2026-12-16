using System.Text.Json;
using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using Xunit;

namespace PaniniTracker.Tests;

public class CollectionServiceTests
{
    private static CollectionService Fifa()
    {
        var collection = new CollectionService();
        var path = Path.Combine(AppContext.BaseDirectory, "PANINI_FIFA2026_ALBUM_LIST.txt");
        collection.ImportAlbumList(File.ReadAllText(path));
        return collection;
    }

    [Fact]
    public void CocaColaIsRequiredAndFilterable()
    {
        var c = Fifa();
        c.AddOwnedCodes(c.AllStickers.Where(code => !code.StartsWith("COC")).ToList());
        Assert.Equal(979, c.GetSummary().Owned);
        Assert.Equal(98.8, c.GetSummary().CompletionPercentage);
        Assert.Equal(12, c.GetSummary().Missing);
        Assert.Contains("Coca-Cola", c.GetGroups());
        Assert.Equal(12, c.GetMissingRows("", "Coca-Cola", "Σελίδα").Count);
        Assert.Equal(12, c.GetMissingRows("", "ΟΛΑ", "Σελίδα", "Coca-Cola").Count);
        c.AddOwnedCodes("coc1-coc12");
        c.AddOwnedCodes("COC1");
        Assert.Equal(12, c.GetOwnedRows("", "Coca-Cola", "Σελίδα").Count);
        Assert.Single(c.GetDuplicateRows("", "Coca-Cola", "Σελίδα"));
        Assert.Equal(12, c.GetCategorySummary("Coca-Cola").Owned);
        Assert.Equal(100d, c.GetGroupStats().Single(g => g.Group == "Coca-Cola").CompletionPercentage);
        Assert.Equal(991, c.GetSummary().Owned);
        Assert.Equal(100d, c.GetSummary().CompletionPercentage);
    }

    [Fact]
    public void FifaListHas991UniqueStickersAndExpectedPages()
    {
        var c = Fifa();
        Assert.Equal(991, c.AllStickers.Count);
        Assert.Equal(991, c.StickerPages.Count);
        Assert.Equal(1, c.StickerPages["FWC1"]);
        Assert.Equal(109, c.StickerPages["FWC19"]);
        Assert.Equal(8, c.StickerPages["MEX1"]);
        Assert.Equal(82, c.StickerPages["ARG20"]);
        Assert.Equal(104, c.StickerPages["PAN20"]);
        Assert.Equal(991, c.GetSummary().Missing);
    }

    [Fact]
    public void AddNormalizesCodesExpandsRangesAndTracksUnknowns()
    {
        var c = Fifa();
        var result = c.AddOwnedCodes("arg1-3, mex5; FWC20");
        Assert.Equal(4, result.Added);
        Assert.Equal(1, result.Unknown);
        Assert.True(c.OwnedStickers.SetEquals(new[] { "ARG1", "ARG2", "ARG3", "MEX5" }));
        Assert.Equal("FWC20", Assert.Single(c.IgnoredCodes));
    }

    [Fact]
    public void RepetitionsWithinOneBatchAreCollapsedButLaterAddsCountAsDuplicates()
    {
        var c = Fifa();
        var first = c.AddOwnedCodes("ARG1 ARG1");
        Assert.Equal(1, first.Added);
        Assert.Equal(0, first.Duplicates);
        Assert.Equal(1, c.AddOwnedCodes("ARG1").Duplicates);
        c.AddOwnedCodes("ARG1");
        Assert.Single(c.OwnedStickers);
        Assert.Equal(2, c.GetTotalDuplicates());
        var row = Assert.Single(c.GetDuplicateRows("", "ARG", "Σελίδα"));
        Assert.Equal(("ARG1", 2), (row.Code, row.Count));
    }

    [Fact]
    public void DuplicateFileParserPreservesRepetitions()
    {
        Assert.Equal(new[] { "ARG1", "ARG1", "ARG2" },
            CollectionService.ParseDuplicateCodes("arg1, ARG1-ARG2"));
    }

    [Fact]
    public void SingleAndBulkRemovalRestoreMissingCount()
    {
        var c = Fifa();
        c.AddOwnedCodes("ARG1-4");
        Assert.True(c.RemoveOwnedCode(" arg1 "));
        Assert.False(c.RemoveOwnedCode("ARG1"));
        Assert.Equal(2, c.RemoveOwnedCodes("ARG2-3 MEX1"));
        Assert.Equal("ARG4", Assert.Single(c.OwnedStickers));
        Assert.Equal(990, c.GetSummary().Missing);
    }

    [Fact]
    public void MissingRowsFilterByGroupAndSearchAndExportByPage()
    {
        var c = new CollectionService();
        c.ImportAlbumList(string.Join(Environment.NewLine, "8 | MEX1", "1 | FWC1-FWC3"));
        c.AddOwnedCodes("FWC2");
        var rows = c.GetMissingRows("1", "FWC", "Σελίδα");
        Assert.Equal("FWC1", Assert.Single(rows).Code);
        Assert.Equal(string.Join(Environment.NewLine, "1 | FWC1", "1 | FWC3", "8 | MEX1"),
            c.ExportMissingText());
    }

    [Fact]
    public void SummaryCountsUniqueOwnedAndRoundsPercentage()
    {
        var c = Fifa();
        c.AddOwnedCodes("ARG1-20 MEX1-19");
        c.AddOwnedCodes("ARG1");
        var summary = c.GetSummary();
        Assert.Equal((991, 39, 952), (summary.Total, summary.Owned, summary.Missing));
        Assert.Equal(3.9, summary.CompletionPercentage);
    }

    [Fact]
    public void GroupStatsAndTopFiveExcludeCompletedGroupsFromRanking()
    {
        var c = Fifa();
        c.AddOwnedCodes("ARG1-20 MEX1-19");
        var groups = c.GetGroupStats();
        Assert.Equal(50, groups.Count);
        Assert.Equal(19, groups.Single(g => g.Group == "FWC").Total);
        var mex = groups.Single(g => g.Group == "MEX");
        Assert.Equal((19, 20, 1, 95d), (mex.Owned, mex.Total, mex.Missing, mex.CompletionPercentage));
        var top = c.GetTop5ClosestGroups();
        Assert.Equal(5, top.Count);
        Assert.Equal("MEX", top[0].Group);
        Assert.DoesNotContain(top, g => g.Group == "ARG");
    }

    [Fact]
    public void LegacyBackupRoundTripsAllFiveFields()
    {
        const string json = """
            {
              "All": ["ARG1", "ARG2"],
              "Owned": ["ARG1"],
              "Ignored": ["XYZ99"],
              "Pages": {"ARG1": 82, "ARG2": 82},
              "Duplicates": {"ARG1": 2}
            }
            """;
        var c = new CollectionService();
        c.LoadData(JsonSerializer.Deserialize<SaveData>(json)!);
        Assert.Equal("ARG2", Assert.Single(c.GetMissingRows("", "ΟΛΑ", "Σελίδα")).Code);
        var saved = JsonSerializer.Serialize(c.GetSaveData());
        var data = JsonSerializer.Deserialize<SaveData>(saved)!;
        Assert.Equal(new[] { "ARG1", "ARG2" }, data.All.OrderBy(code => code));
        Assert.Equal("ARG1", Assert.Single(data.Owned));
        Assert.Equal("XYZ99", Assert.Single(data.Ignored));
        Assert.Equal(2, data.Pages.Count);
        Assert.Equal(82, data.Pages["ARG1"]);
        Assert.Equal(82, data.Pages["ARG2"]);
        Assert.Equal(new KeyValuePair<string, int>("ARG1", 2), Assert.Single(data.Duplicates));
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"Duplicates\": null")]
    public void LegacyBackupWithoutDuplicateCountsLoadsAsEmpty(string optionalField)
    {
        var json = """{"All":["ARG1"],"Owned":["ARG1"],"Ignored":[],"Pages":{"ARG1":82}"""
            + optionalField + "}";
        var c = new CollectionService();
        c.LoadData(JsonSerializer.Deserialize<SaveData>(json)!);
        Assert.Equal(1, c.GetSummary().Owned);
        Assert.Empty(c.DuplicateStickers);
    }
}
