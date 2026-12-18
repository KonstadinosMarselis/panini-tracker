using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using System.Text.Json;
using Xunit;

namespace PaniniTracker.Tests;

public class StatisticsTests
{
    private static CollectionService Load(bool euro = false)
    {
        var c = new CollectionService(euro ? AlbumDefinition.EuroLeague : AlbumDefinition.Fifa);
        var file = euro ? "PANINI_EUROLEAGUE2026_2027_ALBUM_LIST.txt" : "PANINI_FIFA2026_ALBUM_LIST.txt";
        c.ImportAlbumList(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file)));
        return c;
    }

    [Fact]
    public void EmptyListHasFinitePercentages()
    {
        var s = new CollectionService().GetStatistics();
        Assert.Equal(0, s.Base.Percent);
        Assert.Equal(0, s.PagePercent);
        Assert.Empty(s.TopCodes);
    }

    [Theory]
    [InlineData(false, 991, 48)]
    [InlineData(true, 468, 20)]
    public void EmptyAndFullExcludeSpecialTeamsAndOptionalPages(bool euro, int count, int teams)
    {
        var c = Load(euro);
        var empty = c.GetStatistics();
        Assert.Equal(count, empty.Base.Missing);
        Assert.Equal(teams, empty.Teams.Length);
        Assert.Equal(0, empty.CompletedPages);
        Assert.Equal(0, empty.CompletedTeams);
        Assert.Empty(empty.Closest);
        Assert.Equal(5, empty.MostMissing.Length);
        Assert.Equal(empty.Teams.Take(5), empty.MostMissing);
        c.AddOwnedCodes(empty.Base.Codes.ToList());
        var full = c.GetStatistics();
        Assert.Equal(100, full.Base.Percent);
        Assert.Equal(100, full.PagePercent);
        Assert.Equal(teams, full.CompletedTeams);
        Assert.Empty(full.Closest);
        Assert.Empty(full.MostMissing);
        Assert.Equal(0, full.Extras.Owned);
        Assert.Equal(count, full.Pages.Sum(x => x.Total));
    }

    [Fact]
    public void OnlyPartialTeamsRankAndTiesKeepCodeOrder()
    {
        var c = Load();
        c.AddOwnedCodes("ARG1-ARG20 BRA1 MEX1 KOR1-KOR19");
        var s = c.GetStatistics();
        Assert.Equal(new[] { "KOR", "BRA", "MEX" }, s.Closest.Select(x => x.Name));
        Assert.All(s.MostMissing, row => Assert.Equal(0, row.Owned));
        c.AddOwnedCodes("RSA1 CAN1 HAI1");
        Assert.Equal(5, c.GetStatistics().Closest.Length);
    }

    [Fact]
    public void FifaNamesCoverTheActualListAndKeepNavigationCodes()
    {
        var c = Load();
        var before = JsonSerializer.Serialize(c.GetSaveData());
        var s = c.GetStatistics();
        Assert.Equal(48, s.Teams.Length);
        Assert.All(s.Teams, row =>
        {
            Assert.EndsWith(" · " + row.Name, row.DisplayName);
            Assert.InRange((int)row.DisplayName[0], 0x370, 0x3ff);
            Assert.All(row.Codes, code => Assert.StartsWith(row.Name, code));
        });
        Assert.Equal("Αργεντινή · ARG", Assert.Single(s.FindTeams("arg")).DisplayName);
        Assert.Equal("Αγγλία · ENG", s.FindTeams("").First().DisplayName);
        Assert.Equal(before, JsonSerializer.Serialize(c.GetSaveData()));
    }

    [Theory]
    [InlineData("ΑΡΓΕΝΤΙΝΗ")]
    [InlineData("αργεντινή")]
    [InlineData("aRg")]
    public void TeamSearchKeepsExactStickers(string query)
    {
        var row = Assert.Single(Load().GetStatistics().FindTeams(query));
        Assert.Equal("ARG", row.Name);
        Assert.Contains("ARG1", row.Codes);
        Assert.DoesNotContain("BRA1", row.Codes);
    }

    [Theory]
    [InlineData("CUSTOM")]
    [InlineData("FWC")]
    [InlineData("Coca-Cola")]
    public void NonCountriesKeepTheirLabels(string name)
    {
        Assert.Equal(name, TeamNames.Display(AlbumDefinition.Fifa, name));
        Assert.Equal("ARG", TeamNames.Display(AlbumDefinition.EuroLeague, "ARG"));
    }

    [Fact]
    public void FifaGroupsAndRankings()
    {
        var c = Load();
        c.AddOwnedCodes("ARG1-ARG20 MEX1-MEX19 COC1-COC12 FWC1");
        var s = c.GetStatistics();
        Assert.Equal(1, s.CompletedTeams);
        Assert.Equal("MEX", s.Closest.First().Name);
        Assert.DoesNotContain(s.MostMissing, x => x.Name == "ARG");
        Assert.All(s.MostMissing, x => Assert.Equal(20, x.Missing));
        Assert.Equal(19, s.Categories.Single(x => x.Name == "FWC").Total);
        Assert.Equal(12, s.Categories.Single(x => x.Name == "Coca-Cola").Owned);
        Assert.Equal(52, s.Base.Owned);
        Assert.Equal(0, s.Pages.Single(x => x.Name == "Σελίδα 112").Missing);
    }

    [Fact]
    public void EuroPagesAndExtrasAreIndependent()
    {
        var euro = Load(true);
        var fifa = Load();
        euro.AddOwnedCodes("1 2 S233 SR233 233");
        euro.ChangeQuantity("SR233", 1);
        var s = euro.GetStatistics();
        Assert.Equal(54, s.Pages.Length);
        Assert.DoesNotContain(s.Pages, x => x.Name == "Σελίδα 49");
        Assert.Equal(1, s.CompletedPages);
        Assert.Equal(3, s.Base.Owned);
        Assert.Equal(40, s.Extras.Total);
        Assert.Equal(2, s.Extras.Owned);
        Assert.Equal(1, s.Extras.Duplicates);
        Assert.Equal(20, s.Categories.Single(x => x.Name == "Toon Stars").Total);
        Assert.Equal(108, s.Categories.Sum(x => x.Total));
        Assert.Equal(2, s.Optional.Length);
        Assert.All(s.Optional, x => Assert.Equal(20, x.Total));
        Assert.Equal(6, s.All.Copies);
        Assert.Equal(0, fifa.GetStatistics().All.Copies);
    }

    [Fact]
    public void LegacyCopiesReserveOneAndDoNotModifySave()
    {
        var c = Load();
        c.DuplicateStickers["ARG1"] = 3;
        c.DuplicateStickers["ARG2"] = 1;
        c.DuplicateStickers["UNKNOWN"] = 7;
        var before = JsonSerializer.Serialize(c.GetSaveData());
        var s = c.GetStatistics();
        Assert.Equal(4, s.All.Copies);
        Assert.Equal(2, s.LooseCodes);
        Assert.Equal(2, s.All.Duplicates);
        Assert.Equal(1, s.DuplicateCodes);
        Assert.Equal(0, s.Base.Owned);
        Assert.Equal(before, JsonSerializer.Serialize(c.GetSaveData()));
    }

    [Fact]
    public void SnapshotsAndNaturalTieBreaksFollowEdits()
    {
        var c = Load(true);
        foreach (var code in new[] { "10", "9", "8", "7", "6", "5" })
            for (int i = 0; i < 3; i++) c.ChangeQuantity(code, 1);
        var first = c.GetStatistics();
        Assert.Equal(new[] { "5", "6", "7", "8", "9" }, first.TopCodes.Select(x => x.Name));
        c.ChangeQuantity("10", 1);
        var second = c.GetStatistics();
        Assert.Equal(12, first.All.Duplicates);
        Assert.Equal(13, second.All.Duplicates);
        Assert.Equal("10", second.TopCodes[0].Name);
        Assert.Equal(19, second.All.Copies);
    }
}
