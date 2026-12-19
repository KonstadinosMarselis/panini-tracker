using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using System.Text.Json;
using Xunit;

namespace PaniniTracker.Tests;

public class AlbumParserTests
{
    private static readonly AlbumDefinition Synthetic = new("synthetic", "Test");

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public void FifaMatchesEveryPage(string newline)
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "PANINI_FIFA2026_ALBUM_LIST.txt"));
        var c = new CollectionService();
        c.ImportAlbumList(source.ReplaceLineEndings(newline));
        Assert.Equal(991, c.AllStickers.Count);
        Assert.Equal(991, c.StickerPages.Count);
        var teams = ("MEX RSA KOR CZE CAN BIH QAT SUI BRA MAR HAI SCO USA PAR AUS TUR GER CUW CIV ECU NED JPN SWE TUN " +
            "BEL EGY IRN NZL ESP CPV KSA URU FRA SEN IRQ NOR ARG ALG AUT JOR POR COD UZB COL ENG CRO GHA PAN").Split(' ');
        for (int i = 0; i < teams.Length; i++)
            for (int j = 1; j <= 20; j++)
                Assert.Equal((i < 24 ? 8 : 10) + 2 * i, c.StickerPages[teams[i] + j]);
        int[] pages = [1,1,1,1,2,2,3,3,106,106,107,107,107,108,108,109,109,109,109];
        for (int i = 0; i < pages.Length; i++)
            Assert.Equal(pages[i], c.StickerPages["FWC" + (i + 1)]);
        for (int i = 1; i <= 12; i++)
            Assert.Equal(112, c.StickerPages["COC" + i]);
        Assert.Null(c.GetSaveData().Metadata);
    }

    [Fact]
    public void GroupSizesCanVaryAndLetterCodesCanBeLiteral()
    {
        var c = new CollectionService(Synthetic with { DefaultGroupSize = 3, InferGroupFromPrefix = true });
        c.ImportAlbumList("1 | AB\n2 | ABC1-5");
        c.AddOwnedCodes("ABC2 AB2");
        Assert.Equal(3, c.GetGroupStats().Single(g => g.Group == "AB").Total);
        Assert.Equal(5, c.GetGroupStats().Single(g => g.Group == "ABC").Total);
        Assert.Equal(2, c.GetMissingRows("", "AB", "").Count);
        Assert.Equal("AB2", Assert.Single(c.GetOwnedRows("", "AB", "")).Code);
        Assert.Equal("AB", Assert.Single(AlbumListParser.Parse("1 | AB", Synthetic)).Code);
    }

    [Fact]
    public void ExplicitGroupOverridesPrefixAndCategoryIsIndependent()
    {
        var c = new CollectionService();
        c.ImportAlbumList("7 | 001-003 ARG1 | Team One | Special\n8 | 004 | | Extra");
        c.AddOwnedCodes("001-002 ARG1");
        c.AddOwnedCodes("ARG1");
        var stats = Assert.Single(c.GetGroupStats());
        Assert.Equal(("Team One", 4, 3), (stats.Group, stats.Total, stats.Owned));
        Assert.Equal("003", Assert.Single(c.GetMissingRows("", "Team One", "")).Code);
        Assert.Single(c.GetDuplicateRows("", "Team One", ""));
        Assert.Empty(c.GetOwnedRows("", "ARG", ""));
        Assert.Equal("Special", c.Metadata["001"].Category);
        Assert.Equal("Extra", c.Metadata["004"].Category);
        Assert.Equal(8, c.StickerPages["004"]);
        Assert.Equal(2, c.RemoveOwnedCodes("002-001"));
    }

    [Theory]
    [InlineData("1-3", "1 2 3")]
    [InlineData("009-011", "009 010 011")]
    [InlineData("x008-X010", "X008 X009 X010")]
    [InlineData("a2b03-01", "A2B01 A2B02 A2B03")]
    [InlineData("0 00 01 1 A1B", "0 00 01 1 A1B")]
    [InlineData("2147483646-2147483647", "2147483646 2147483647")]
    public void InputAndListUseSameCodes(string input, string expected)
    {
        var codes = expected.Split(' ');
        Assert.Equal(codes, CollectionService.ParseCodes(input));
        Assert.Equal(codes, AlbumListParser.Parse("1 | " + input, Synthetic).Select(s => s.Code));
    }

    [Fact]
    public void DuplicateFilePreservesOccurrencesAndSkipsUnknownOnlyAfterConsent()
    {
        var c = new CollectionService(Synthetic);
        c.ImportAlbumList("1 | 001-002");
        var plan = c.PrepareQuantities("001 001-002 X9 X9", QuantityMode.Copies);
        Assert.Equal(3, plan.ValidCount);
        Assert.Equal(new[] { "X9", "X9" }, plan.Unknown);
        Assert.Throws<InvalidDataException>(() => plan.Apply());
        Assert.Empty(c.OwnedStickers);
        Assert.Empty(c.DuplicateStickers);
        plan.Apply(validOnly: true);
        Assert.True(c.OwnedStickers.SetEquals(["001", "002"]));
        Assert.Equal(1, c.GetTotalDuplicates());
        Assert.Equal(1, c.DuplicateStickers["001"]);
        Assert.False(c.DuplicateStickers.ContainsKey("X9"));
        Assert.Empty(c.IgnoredCodes);
    }

    [Fact]
    public void LoadingAndExportingSnapshotsDoesNotShareMutableState()
    {
        var a = new CollectionService(Synthetic);
        a.ImportAlbumList("1 | 01-03 | Test | Special");
        a.AddOwnedCodes("01 X");
        a.ImportDuplicates("01");
        var snapshot = a.GetSaveData();
        var b = new CollectionService(Synthetic);
        b.LoadData(snapshot);
        b.ImportDuplicates("01");
        b.StickerPages["01"] = 9;
        b.AddOwnedCodes("02 Y");
        snapshot.Metadata!.Clear();
        snapshot.Pages.Clear();
        snapshot.Duplicates.Clear();
        Assert.Equal(1, a.StickerPages["01"]);
        Assert.Equal(1, a.GetTotalDuplicates());
        Assert.Equal(2, b.GetTotalDuplicates());
        Assert.Single(a.OwnedStickers);
        Assert.Single(a.IgnoredCodes);
        Assert.Equal(3, b.Metadata.Count);
        b.LoadData(new SaveData());
        Assert.Empty(b.Metadata);
        Assert.Equal(3, a.Metadata.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \r\n")]
    [InlineData("1 | 01\nbad")]
    [InlineData("1 | 01\n2 | 01")]
    [InlineData("1 | 01\n2 | A1-B2")]
    [InlineData("1 | 01\n2 | 1-999999999")]
    [InlineData("1 | 01\n2 | 02-")]
    [InlineData("1 | 01\n2 | ")]
    [InlineData("-1 | 01")]
    [InlineData("2 | 02-04")]
    public void InvalidOrDestructiveReplacementLeavesAllDataIntact(string replacement)
    {
        var c = new CollectionService(Synthetic);
        c.ImportAlbumList("1 | 01-02 | Group | Special");
        c.AddOwnedCodes("01 unknown");
        c.ImportDuplicates("01 01");
        var before = JsonSerializer.Serialize(c.GetSaveData());
        Assert.Throws<InvalidDataException>(() => c.ImportAlbumList(replacement));
        Assert.Equal(before, JsonSerializer.Serialize(c.GetSaveData()));
    }
}
