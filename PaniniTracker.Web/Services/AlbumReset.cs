using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;

namespace PaniniTracker.Web.Services;

public sealed class ResetPreview
{
    public string AlbumId { get; }
    public string Backup { get; }
    internal string Original { get; }
    private int consumed;
    internal bool Consume() => Interlocked.Exchange(ref consumed, 1) == 0;
    public void Cancel() => Consume();

    public int Total { get; }
    public int Basic { get; }
    public int Rare { get; }
    public int SuperRare { get; }
    public int Extra => Rare + SuperRare;
    public long Physical { get; }
    public long Available { get; }
    public int DuplicateCodes { get; }
    public int Unknown { get; }
    public bool Custom { get; }

    public static bool HasProgress(CollectionService current) =>
        current.OwnedStickers.Count > 0 || current.IgnoredCodes.Count > 0 ||
        current.DuplicateStickers.Values.Any(n => n > 0);

    public static bool Confirmed(bool accepted, string word) =>
        accepted && word.Trim() == "ΜΗΔΕΝΙΣΜΟΣ";

    internal ResetPreview(CollectionService current, string backup, string original)
    {
        AlbumId = current.Album.Id;
        Backup = backup;
        Original = original;
        Total = current.AllStickers.Count;
        Unknown = current.IgnoredCodes.Count;
        foreach (var code in current.OwnedStickers.Union(current.DuplicateStickers.Keys))
        {
            var quantity = current.GetQuantity(code);
            if (quantity == 0) continue;
            Physical += quantity;
            var available = current.AvailableDuplicates(code);
            Available += available;
            if (available > 0) DuplicateCodes++;
            if (!current.AllStickers.Contains(code)) continue;
            switch (current.Album.HasExtras ? current.CategoryOf(code) : null)
            {
                case StickerEdition.Rare: Rare++; break;
                case StickerEdition.SuperRare: SuperRare++; break;
                default: Basic++; break;
            }
        }
        Custom = !MatchesCatalog(current);
    }

    // Only for the label. The reset payload always comes from the user's saved list.
    private static bool MatchesCatalog(CollectionService current)
    {
        var album = current.Album;
        if (album.ListResource == null) return false;
        var list = AlbumListParser.Parse(AlbumCatalogService.ReadList(album), album);
        return list.Count == current.AllStickers.Count && list.All(s =>
            current.AllStickers.Contains(s.Code) &&
            (current.StickerPages.TryGetValue(s.Code, out var page) ? page : (int?)null) == s.Page &&
            current.Metadata.GetValueOrDefault(s.Code)?.Group == s.Group &&
            current.Metadata.GetValueOrDefault(s.Code)?.Category == s.Category);
    }
}

public sealed partial class AlbumStorageService
{
    private const string Changed = "Η συλλογή άλλαξε. Έλεγξε ξανά την προεπισκόπηση και επιβεβαίωσε από την αρχή.";

    private static string EditorState(AlbumDefinition album, SaveData data)
    {
        var copy = new CollectionService(album);
        copy.LoadData(data);
        return ExportBackup(album, copy.GetSaveData());
    }

    public ResetPreview PreviewReset(CollectionService current)
    {
        var album = current.Album;
        if (!CanEdit(album) || snapshots[Key(album)] is not string saved || !ResetPreview.HasProgress(current))
            throw new InvalidDataException("Δεν υπάρχει διαθέσιμη πρόοδος για μηδενισμό.");
        var original = ExportBackup(album, current.GetSaveData());
        var data = Decode(album, saved, false, out var expanded);
        if (expanded || data.All.Count == 0 || EditorState(album, data) != original)
            throw new InvalidDataException(Changed);
        return new(current, saved, original);
    }

    private static string ClearedPayload(AlbumDefinition album, string saved)
    {
        var data = Decode(album, saved, false, out var expanded);
        if (expanded || data.All.Count == 0) throw new InvalidDataException(Changed);
        data.Owned.Clear();
        data.Duplicates.Clear();
        data.Ignored.Clear();
        var json = ExportBackup(album, data);
        var check = Decode(album, json, false, out var migrated);
        if (migrated || ExportBackup(album, check) != json ||
            check.Owned.Count + check.Duplicates.Count + check.Ignored.Count != 0)
            throw new InvalidDataException("Δεν επιβεβαιώθηκε η διατήρηση της λίστας.");
        return json;
    }

    // Run inside CollectionEditQueue. The expected raw envelope doubles as the backup.
    public async Task ResetAsync(CollectionService current, ResetPreview preview, bool accepted, string word)
    {
        var album = current.Album;
        if (!preview.Consume() || !ResetPreview.Confirmed(accepted, word))
            throw new InvalidDataException("Απαιτείται νέα επιβεβαίωση μηδενισμού.");
        if (!CanEdit(album) || album.Id != preview.AlbumId || !MatchesEditor(album, preview.Backup) ||
            preview.Original != ExportBackup(album, current.GetSaveData()))
            throw new InvalidDataException(Changed);

        var payload = ClearedPayload(album, preview.Backup);
        var candidate = Decode(album, payload, false);
        await WriteVerifiedAsync(Key(album), preview.Backup, payload, "Η αποθήκευση");
        current.LoadData(candidate);
    }

    // Refresh a stale editor without invoking migration or falling back to the legacy key.
    public async Task<bool> RefreshResetAsync(CollectionService current)
    {
        var album = current.Album;
        if (!CanEdit(album)) return false;
        try
        {
            var raw = await browser.ReadRawAsync(Key(album));
            if (MatchesEditor(album, raw)) return false;
            if (raw == null) throw new InvalidDataException(Changed);
            var data = Decode(album, raw, false, out var expanded);
            if (expanded || data.All.Count == 0) throw new InvalidDataException(Changed);
            Remember(album, raw);
            current.LoadData(data);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or Microsoft.JSInterop.JSException)
        {
            snapshots.Remove(Key(album));
            throw;
        }
    }
}
