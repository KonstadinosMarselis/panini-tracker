using PaniniTracker.Core.Models;
using PaniniTracker.Web.Services;
using Xunit;

namespace PaniniTracker.Tests;

public partial class AlbumStorageTests
{
    [Fact]
    public async Task CardReadsBaseAndExtraFromSameCustomSaveWithoutWriting()
    {
        var album = AlbumDefinition.EuroLeague;
        var key = "panini_save_" + album.Id;
        var raw = js.Items[key] = AlbumStorageService.ExportBackup(album, new SaveData
        {
            All = ["001", "002", "X1", "X2", "X3"],
            Owned = ["001", "X1", "X3"],
            Metadata = new()
            {
                ["X1"] = new(null, StickerEdition.Rare),
                ["X2"] = new(null, StickerEdition.Rare),
                ["X3"] = new(null, StickerEdition.SuperRare)
            }
        });
        var preview = await new AlbumCatalogService(Open()).PreviewDetailsAsync(album.Id);
        Assert.Equal(2, preview.Basic.Total);
        Assert.Equal(1, preview.Basic.Owned);
        Assert.Equal(3, preview.Extra!.Total);
        Assert.Equal(2, preview.Extra.Owned);
        Assert.Equal(raw, js.Items[key]);
        Assert.Equal(0, js.Writes);
    }

    [Fact]
    public async Task NewCardsPreviewBothCatalogsWithoutCreatingSaves()
    {
        var catalog = new AlbumCatalogService(Open());
        var fifa = await catalog.PreviewDetailsAsync(Fifa.Id);
        var euro = await catalog.PreviewDetailsAsync(AlbumDefinition.EuroLeague.Id);
        Assert.Null(fifa.Extra);
        Assert.Equal(991, fifa.Basic.Total);
        Assert.Equal(468, euro.Basic.Total);
        Assert.Equal(40, euro.Extra!.Total);
        Assert.Empty(js.Items);
    }
}
