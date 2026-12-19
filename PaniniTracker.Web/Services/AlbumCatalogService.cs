using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;

namespace PaniniTracker.Web.Services;

public sealed class AlbumCatalogService(AlbumStorageService storage)
{
    public IReadOnlyList<AlbumDefinition> Albums { get; init; } =
        Array.AsReadOnly(new[] { AlbumDefinition.Fifa, AlbumDefinition.EuroLeague });

    public AlbumDefinition? Find(string? id) => Albums.FirstOrDefault(a => a.Id == id);

    private AlbumDefinition RequireAvailable(string id) =>
        Find(id) is { IsAvailable: true } album ? album :
            throw new InvalidDataException("Το άλμπουμ δεν είναι διαθέσιμο.");

    internal static string ReadList(AlbumDefinition album)
    {
        if (album.ListResource == null)
            throw new InvalidDataException("Δεν έχει οριστεί λίστα αυτοκόλλητων.");
        using var stream = typeof(AlbumCatalogService).Assembly.GetManifestResourceStream(album.ListResource)
            ?? throw new InvalidDataException("Δεν βρέθηκε η λίστα αυτοκόλλητων.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static CollectionService Create(AlbumDefinition album, SaveData? saved)
    {
        var collection = new CollectionService(album);
        if (saved != null) collection.LoadData(saved);
        else collection.ImportAlbumList(ReadList(album));
        return collection;
    }

    public async Task<CollectionSummary> PreviewAsync(string id) => (await PreviewDetailsAsync(id)).Basic;

    public async Task<(CollectionSummary Basic, CollectionSummary? Extra)> PreviewDetailsAsync(string id)
    {
        var album = RequireAvailable(id);
        var collection = Create(album, await storage.PeekAsync(album));
        return (collection.GetSummary(), album.HasExtras ? collection.GetExtraSummary() : null);
    }

    public async Task<CollectionService> OpenAsync(string id)
    {
        var album = RequireAvailable(id);
        var saved = await storage.LoadAsync(album);
        var collection = Create(album, saved);
        if (saved == null)
            await storage.SaveAsync(album, collection.GetSaveData());
        return collection;
    }
}
