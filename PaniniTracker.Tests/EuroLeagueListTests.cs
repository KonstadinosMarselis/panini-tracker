using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using Xunit;

namespace PaniniTracker.Tests;

public class EuroLeagueListTests
{
    private static CollectionService Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "PANINI_EUROLEAGUE2026_2027_ALBUM_LIST.txt");
        var collection = new CollectionService(AlbumDefinition.EuroLeague);
        collection.ImportAlbumList(File.ReadAllText(path));
        return collection;
    }

    [Fact]
    public void EveryBaseCodeIsOnItsPhysicalPageAndExtrasHaveNoPage()
    {
        var c = Load();
        Assert.Equal(508, c.AllStickers.Count);
        Assert.Equal(468, c.StickerPages.Count);
        Assert.Equal(20, c.GetGroupStats().Count);
        Assert.DoesNotContain(49, c.StickerPages.Values);
        int[] lastOnPage = [2, 8, 18, 26, 34, 40, 52, 58, 70, 76, 88, 94, 106, 112, 124, 130, 142, 148, 160, 166, 178, 184, 196, 202, 214, 220, 232, 241, 252, 258, 270, 276, 288, 294, 306, 312, 324, 330, 342, 348, 360, 366, 378, 384, 396, 402, 414, 420, 420, 428, 436, 444, 452, 460, 468];
        for (int i = 1; i <= 468; i++)
        {
            var code = i.ToString();
            Assert.Contains(code, c.AllStickers);
            Assert.Equal(1 + Array.FindIndex(lastOnPage, end => end >= i), c.StickerPages[code]);
        }
        foreach (var (prefix, category) in new[] { ("S", "Rare"), ("SR", "Super-Rare") })
        {
            Assert.Equal(20, c.GetCategorySummary(category).Total);
            for (int i = 233; i <= 252; i++)
            {
                Assert.Equal(category, c.CategoryOf(prefix + i));
                Assert.False(c.StickerPages.ContainsKey(prefix + i));
            }
        }
        var standard = c.GetMissingRows("", "ΟΛΑ", "Σελίδα", "Toon Stars");
        Assert.Equal(9, standard.Count(s => s.Page == 28));
        Assert.Equal(11, standard.Count(s => s.Page == 29));
    }

    [Fact]
    public void EditionsHaveIndependentInventorySearchAndDuplicates()
    {
        var c = Load();
        Assert.Equal(3, c.AddOwnedCodes("243, s243, sr243").Added);
        c.AddOwnedCodes("S243 sr243");
        c.ImportDuplicates("SR243");
        Assert.Equal(1, c.GetSummary().Owned);
        Assert.Equal(3, c.GetCollectorSummary().Owned);
        Assert.Equal(2, c.GetExtraSummary().Owned);
        Assert.Equal(1, c.DuplicateStickers["S243"]);
        Assert.Equal(2, c.DuplicateStickers["SR243"]);
        Assert.False(c.DuplicateStickers.ContainsKey("243"));
        Assert.Equal("SR243", Assert.Single(c.GetOwnedRows("243", "ΟΛΑ", "", "Super-Rare")).Code);
        Assert.True(c.RemoveOwnedCode("s243"));
        Assert.Equal(1, c.GetQuantity("S243"));
        Assert.Equal(1, c.GetCategorySummary("Rare").Owned);
        Assert.Equal(3, c.GetQuantity("SR243"));
        Assert.True(c.RemoveOwnedCode("s243"));
        Assert.Equal(2, c.GetOwnedRows("243", "ΟΛΑ", "").Count);
        Assert.Equal(1, c.GetCategorySummary("Toon Stars").Owned);
        Assert.Equal(0, c.GetCategorySummary("Rare").Owned);
    }

    [Fact]
    public void CompletionAndExportsKeepExtrasSeparate()
    {
        var c = Load();
        Assert.Equal("2", c.GetMissingRows("", "ΟΛΑ", "Κωδικός")[1].Code);
        Assert.Equal(468, c.AddOwnedCodes("1-468").Added);
        Assert.Equal(100d, c.GetSummary().CompletionPercentage);
        Assert.Equal(20, c.GetCategorySummary("Toon Stars").Owned);
        Assert.Equal(468, c.GetCollectorSummary().Owned);
        Assert.Empty(c.GetMissingRows("", "ΟΛΑ", ""));
        Assert.Empty(c.ExportMissingText());
        Assert.Equal(40, c.GetMissingRows("", "ΟΛΑ", "", extras: true).Count);
        Assert.Equal(40, c.ExportMissingText(true).Split(Environment.NewLine).Length);
        c.AddOwnedCodes("s233-S252");
        Assert.Equal(20, c.GetMissingRows("", "ΟΛΑ", "", "Super-Rare", true).Count);
        Assert.Empty(c.GetMissingRows("", "ΟΛΑ", "", "Rare", true));
        c.AddOwnedCodes("SR233-SR252");
        Assert.Equal(508, c.GetCollectorSummary().Owned);
        Assert.Equal(100d, c.GetCollectorSummary().CompletionPercentage);
        Assert.Empty(c.ExportMissingText(true));
        Assert.Equal(18, c.RemoveOwnedCodes("271-288"));
        Assert.Equal(18, c.GetMissingRows("", "Olympiacos Piraeus", "").Count);
    }

    [Fact]
    public void OpeningSectionsUseCategoriesAndCorrectPages()
    {
        var c = Load();
        int[] lastCodes = [2, 8, 18, 26, 34];
        string[] labels = ["Introduction", "2025–26 Awards", "2025–26 Awards",
            "2025–26 Magic Moments", "2025–26 Final Four"];
        int number = 1;
        for (int page = 1; page <= 5; page++)
        {
            for (; number <= lastCodes[page - 1]; number++)
            {
                string code = number.ToString();
                Assert.Equal(page, c.StickerPages[code]);
                Assert.Null(c.Metadata[code].Group);
                Assert.Equal(labels[page - 1], c.Metadata[code].Category);
            }
        }
    }

    [Theory]
    [InlineData(6, 35, "Anadolu Efes Istanbul")]
    [InlineData(8, 53, "Armani Olimpia Milan")]
    [InlineData(10, 71, "Besiktas Istanbul")]
    [InlineData(12, 89, "Crvena Zvezda Meridianbet Belgrade")]
    [InlineData(14, 107, "Dubai Basketball")]
    [InlineData(16, 125, "FC Barcelona")]
    [InlineData(18, 143, "FC Bayern Munich")]
    [InlineData(20, 161, "Fenerbahce Tarfin Istanbul")]
    [InlineData(22, 179, "Hapoel IBI Tel Aviv")]
    [InlineData(24, 197, "Kosner Baskonia Vitoria-Gasteiz")]
    [InlineData(26, 215, "LDLC ASVEL Villeurbanne")]
    [InlineData(30, 253, "Maccabi Rapyd Tel Aviv")]
    [InlineData(32, 271, "Olympiacos Piraeus")]
    [InlineData(34, 289, "Panathinaikos AKTOR Athens")]
    [InlineData(36, 307, "Paris Basketball")]
    [InlineData(38, 325, "Partizan Mozzart Bet Belgrade")]
    [InlineData(40, 343, "Real Madrid")]
    [InlineData(42, 361, "Valencia Basket")]
    [InlineData(44, 379, "Virtus Bologna")]
    [InlineData(46, 397, "Zalgiris Kaunas")]
    public void TeamHasSixThenTwelveStickers(int page, int start, string team)
    {
        var c = Load();
        for (int i = 0; i < 18; i++)
        {
            var code = (start + i).ToString();
            Assert.Equal(page + (i < 6 ? 0 : 1), c.StickerPages[code]);
            Assert.Equal(team, c.Metadata[code].Group);
        }
        c.AddOwnedCodes($"{start}-{start + 5}");
        var stats = Assert.Single(c.GetGroupStats(), row => row.Group == team);
        Assert.Equal((18, 6, 12), (stats.Total, stats.Owned, stats.Missing));
    }
}
