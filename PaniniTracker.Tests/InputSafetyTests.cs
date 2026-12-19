using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using PaniniTracker.Web.Services;
using System.Text;
using Xunit;

namespace PaniniTracker.Tests;

public class InputSafetyTests
{
    [Theory]
    [InlineData("ARG1-ARG20;fwc19\u00a0COC12", 22)]
    [InlineData("1-468 S233-S252 SR233-SR252", 508)]
    [InlineData("001-003,AA10-AA2", 12)]
    [InlineData("2147483646-2147483647", 2)]
    [InlineData("AA1-AA3 aa2-AA3", 5)]
    public void RangesKeepPhysicalCounts(string input, int count) =>
        Assert.Equal(count, CollectionService.ParseDuplicateCodes(input).Count);

    [Fact]
    public void UnrecognizedTokensRemainDistinct() =>
        Assert.Equal(new[] { "001", "1", "ΑRG1", "ARG1", "A\u200BB", "AB", "A1-B2", "-1", "1.5", "1E3" },
            CollectionService.ParseCodes("001 1 ΑRG1 arg1 A\u200BB AB A1-B2 -1 1.5 1e3"));

    [Fact]
    public void RejectWholeBatchAndPreserveCustomList()
    {
        var c = new CollectionService();
        c.ImportAlbumList("1|001|Αθήνα 🏀|Ειδικά");
        var before = System.Text.Json.JsonSerializer.Serialize(c.GetSaveData());
        var range = new string('A', 60) + "1-100000";
        Assert.Throws<InvalidDataException>(() => c.ImportAlbumList("1|" + range));
        Assert.Throws<InvalidDataException>(() => CollectionService.ParseCodes("001 " + range.Replace("100000", "99999")));
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(c.GetSaveData()));
    }

    [Theory]
    [InlineData("1-100001")]
    [InlineData("2-2147483648")]
    [InlineData("1-50000 1-50001")]
    public void RejectOversize(string input) =>
        Assert.Throws<InvalidDataException>(() => CollectionService.ParseCodes(input));

    [Fact]
    public void ExactCharacterBudget()
    {
        var code = new string('A', 5242880);
        Assert.Single(CollectionService.ParseCodes(code));
        Assert.Throws<InvalidDataException>(() => CollectionService.ParseCodes(code + " B"));
    }

    [Theory]
    [InlineData("200B")]
    [InlineData("202E")]
    [InlineData("2066")]
    public void FormatControlsBeforeFormula(string hex)
    {
        var value = (char)Convert.ToInt32(hex, 16) + "=1";
        var c = new CollectionService();
        c.LoadData(new() { All = ["001"], Metadata = new() { ["001"] = new("Ελλάδα", value) } });
        var csv = TradeListService.Create(AlbumDefinition.Fifa, c, new(TradeKind.Missing)).Csv;
        Assert.Contains("\"'" + value + "\"", csv);
        Assert.Equal(value, c.GetSaveData().Metadata!["001"].Category);
    }

    [Theory]
    [InlineData("")]
    [InlineData("410042")]
    [InlineData("FFC0")]
    [InlineData("FFFE4100FF")]
    [InlineData("EFBBBF20")]
    public async Task InvalidFile(string hex) =>
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ImportText.DecodeAsync(new MemoryStream(Convert.FromHexString(hex)), 10));

    [Fact]
    public async Task ActualStreamLimitAndBom()
    {
        foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32 })
        {
            var bytes = encoding.GetPreamble().Concat(encoding.GetBytes("Άλμπουμ")).ToArray();
            Assert.Equal("Άλμπουμ", await ImportText.DecodeAsync(new MemoryStream(bytes), bytes.Length));
            await Assert.ThrowsAsync<IOException>(() => ImportText.DecodeAsync(new MemoryStream(bytes), bytes.Length - 1));
        }
    }
}
