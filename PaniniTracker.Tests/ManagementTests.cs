using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using System.Text.Json;
using Xunit;

namespace PaniniTracker.Tests;

public class ManagementTests
{
    [Theory]
    [InlineData(false, "ARG1", "ARG2")]
    [InlineData(true, "1", "2")]
    public void TextFilesHaveDistinctRepetitionRules(bool euro, string first, string second)
    {
        var c = new CollectionService(euro ? AlbumDefinition.EuroLeague : AlbumDefinition.Fifa);
        c.ImportAlbumList($"1 | {first}-{second}");
        var text = $"{first},{first};{second}\r\n{second} {first}";
        c.AddOwnedCodes(text);
        Assert.Equal(2, c.OwnedStickers.Count);
        Assert.Empty(c.DuplicateStickers);
        c.AddOwnedCodes(text);
        Assert.Equal(2, c.GetTotalDuplicates());
        c.ImportDuplicates(text);
        Assert.Equal(4, c.DuplicateStickers[first]);
        Assert.Equal(3, c.DuplicateStickers[second]);
    }

    [Fact]
    public void ReadingIgnoredAndBothExportsDoesNotMutateCollection()
    {
        var c = new CollectionService(AlbumDefinition.EuroLeague);
        c.ImportAlbumList(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "PANINI_EUROLEAGUE2026_2027_ALBUM_LIST.txt")));
        c.AddOwnedCodes("1 S233 UNKNOWN UNKNOWN");
        var before = JsonSerializer.Serialize(c.GetSaveData());
        Assert.Equal("UNKNOWN", Assert.Single(c.GetIgnoredRows("", "ΟΛΑ", "Σελίδα")).Code);
        var required = c.ExportMissingText().Split(Environment.NewLine);
        var optional = c.ExportMissingText(true).Split(Environment.NewLine);
        Assert.Equal(467, required.Length);
        Assert.Equal(39, optional.Length);
        Assert.DoesNotContain("S233", optional);
        Assert.Contains("SR233", optional);
        Assert.Equal(before, JsonSerializer.Serialize(c.GetSaveData()));
    }
}
