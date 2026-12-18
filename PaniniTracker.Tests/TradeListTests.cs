using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using System.Text.Json;
using Xunit;

namespace PaniniTracker.Tests;

public class TradeListTests
{
    private static CollectionService Sample()
    {
        var c = new CollectionService();
        c.LoadData(new()
        {
            All = ["ARG10", "ARG2", "ARG1", "BRA1", "COC1", "FWC1"],
            Owned = ["ARG1", "BRA1"], Duplicates = new() { ["ARG1"] = 2 },
            Pages = new() { ["ARG10"] = 1, ["ARG2"] = 2 }, Ignored = ["XYZ"]
        });
        return c;
    }

    private static TradeList Make(TradeOptions options, CollectionService? collection = null,
        HashSet<string>? scope = null) =>
        TradeListService.Create(AlbumDefinition.Fifa, collection ?? Sample(), options, scope);

    [Theory]
    [InlineData(TradeKind.Missing, 4, "ARG2, ARG10")]
    [InlineData(TradeKind.Owned, 2, "ARG1 (×3), BRA1")]
    [InlineData(TradeKind.Duplicates, 1, "ARG1 (×2)")]
    [InlineData(TradeKind.Trade, 5, "Διαθέτω (1 κωδικός)")]
    public void UniquePhysicalAndAvailable(TradeKind kind, int count, string expected)
    {
        var list = Make(new(kind));
        Assert.Equal(count, list.Count);
        Assert.Contains(expected, list.Text);
        Assert.DoesNotContain("XYZ", list.Text + list.Csv);
        Assert.Equal(count + 1, list.Csv.Split("\r\n").Length);
        if (kind == TradeKind.Trade)
        {
            Assert.Contains("Ψάχνω", list.Text);
            Assert.Contains(";3;2", list.Csv);
            Assert.Contains(";0;0", list.Csv);
            Assert.Equal(2, list.Available);
        }
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 2)]
    public void LegacyReservesOneWithoutWriting(int copies, int available)
    {
        var c = Sample();
        c.OwnedStickers.Clear();
        c.DuplicateStickers["ARG1"] = copies;
        var before = JsonSerializer.Serialize(c.GetSaveData());
        Assert.Equal(available, Make(new(TradeKind.Trade), c).Available);
        Assert.Equal(1, Make(new(TradeKind.Owned), c).Count);
        Assert.Equal(5, Make(new(TradeKind.Missing), c).Count);
        Assert.Equal(before, JsonSerializer.Serialize(c.GetSaveData()));
    }

    [Fact]
    public void QuickDownloadReservesLegacyCopy()
    {
        var c = new CollectionService();
        c.AllStickers.Add("A1");
        c.DuplicateStickers["A1"] = 1;
        Assert.False(c.HasExportableMissing(false));
        Assert.Empty(c.ExportMissingText());
        Assert.Empty(c.OwnedStickers);
        Assert.Equal(1, c.DuplicateStickers["A1"]);
    }

    [Fact]
    public void FifaGroups()
    {
        var text = Make(new(TradeKind.Missing, Group: true)).Text;
        Assert.Contains("Αργεντινή · ARG", text);
        Assert.Contains("Coca-Cola\nCOC1", text);
        Assert.Contains("FWC\nFWC1", text);
    }

    [Theory]
    [InlineData(true, false, false, "2, 10, 100", 3)]
    [InlineData(false, true, false, "S233", 1)]
    [InlineData(false, false, true, "SR234", 1)]
    [InlineData(true, true, true, "Super-Rare που διαθέτω", 5)]
    [InlineData(false, false, false, "", 0)]
    public void Editions(bool basic, bool rare, bool super, string expected, int count)
    {
        var album = AlbumDefinition.EuroLeague;
        var c = new CollectionService(album);
        c.LoadData(new()
        {
            All = ["100", "10", "2", "SR234", "S233"], Owned = ["SR234"],
            Duplicates = new() { ["SR234"] = 1 },
            Metadata = new() { ["SR234"] = new(null, "Super-Rare"), ["S233"] = new(null, "Rare") }
        });
        var list = TradeListService.Create(album, c, new(TradeKind.Trade, basic, rare, super));
        Assert.Equal(count, list.Count);
        Assert.Contains(expected, list.Text);
        if (rare) Assert.Contains("\"Rare\";;", list.Csv);
        if (super) Assert.Contains("\"Super-Rare\";;", list.Csv);
        if (count == 0) Assert.NotEmpty(list.Message);
        Assert.DoesNotContain("ARG", list.Text);
        Assert.DoesNotContain("SR234", Make(new(TradeKind.Trade)).Text);
    }

    [Theory]
    [InlineData(", ")]
    [InlineData(" ")]
    [InlineData("\n")]
    public void Formatting(string separator)
    {
        var list = Make(new(TradeKind.Trade, Title: false, Quantities: false, Counts: false,
            Separator: separator, ByPage: true));
        Assert.StartsWith("Ψάχνω:\nARG10" + separator + "ARG2", list.Text);
        Assert.DoesNotContain("×", list.Text);
        Assert.Contains(";3;2", list.Csv);
    }

    [Fact]
    public void SharedFiltersAndExactStatisticsScopeAcrossStatuses()
    {
        var c = Sample();
        var rows = c.GetAllRows("ARG", "ARG", "Σελίδα");
        var scope = rows.Select(r => r.Code).Intersect(["ARG1", "ARG10", "BRA1"]).ToHashSet();
        var list = Make(new(TradeKind.Trade), c, scope);
        Assert.Equal(2, list.Count);
        Assert.Contains("ARG10", list.Text);
        Assert.Contains("ARG1 (×2)", list.Text);
        Assert.DoesNotContain("BRA1", list.Text);
        Assert.Empty(Make(new(TradeKind.Trade), c, []).Text);
    }

    [Fact]
    public void BeyondPaginationAndComplete()
    {
        var c = new CollectionService();
        c.AllStickers.UnionWith(Enumerable.Range(1, 991).Select(i => $"A{i}"));
        var scope = c.GetAllRows("A", "ΟΛΑ", "Κωδικός").Select(x => x.Code).ToHashSet();
        Assert.Equal(991, Make(new(TradeKind.Missing), c, scope).Count);
        Assert.NotEmpty(Make(new(TradeKind.Trade), c).Message);
        c.OwnedStickers.UnionWith(c.AllStickers);
        Assert.Empty(Make(new(TradeKind.Missing), c).Csv);
        Assert.Empty(Make(new(TradeKind.Trade), c).Text);
        Assert.Equal(991, Make(new(TradeKind.Owned), c).Count);
    }

    [Theory]
    [InlineData("=1")]
    [InlineData(" +1")]
    [InlineData("-cmd")]
    [InlineData("@cmd")]
    [InlineData("\t=cmd")]
    [InlineData("\r\n=1")]
    public void SafeCustomCsv(string formula)
    {
        var c = new CollectionService();
        c.LoadData(new()
        {
            All = ["001", formula],
            Metadata = new() { ["001"] = new("Ομάδα;\"Α\"\nΒ", formula) }
        });
        var csv = Make(new(TradeKind.Missing), c).Csv;
        Assert.Contains("\"001\";\"Ομάδα;\"\"Α\"\"\nΒ\";\"'" + formula + "\"", csv);
        Assert.Contains("\r\n\"'" + formula + "\"", csv);
    }
}
