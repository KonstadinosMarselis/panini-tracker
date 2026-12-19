using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;

namespace PaniniTracker.Web.Services;

// Snapshot taken when the confirmation opens. Never infer quantities from Ignored.
public sealed class UnknownEdit
{
    internal string AlbumId { get; }
    internal string Expected { get; }
    internal string Original { get; }
    internal bool Used { get; set; }
    public IReadOnlyList<string> Sources { get; }
    public bool Correction { get; }

    internal UnknownEdit(CollectionService collection, string expected, string[] codes, bool correction)
    {
        AlbumId = collection.Album.Id;
        Expected = expected;
        Original = AlbumStorageService.ExportBackup(collection.Album, collection.GetSaveData());
        Sources = Array.AsReadOnly(codes);
        Correction = correction;
    }
}

public sealed partial class AlbumStorageService
{
    public UnknownEdit PreviewUnknown(CollectionService current, IEnumerable<string> sources, bool correction)
    {
        var codes = sources.Distinct(StringComparer.Ordinal).ToArray();
        if (Locked || !snapshots.TryGetValue(Key(current.Album), out var expected) || expected == null ||
            codes.Length == 0 || correction && codes.Length != 1 ||
            codes.Any(code => !current.IgnoredCodes.Contains(code)))
            throw new InvalidDataException("Η επιλογή δεν είναι διαθέσιμη. Ανανέωσε τη συλλογή.");
        return new(current, expected, codes, correction);
    }

    // Called inside CollectionEditQueue, including publication to the active editor.
    public async Task ApplyUnknownAsync(CollectionService current, UnknownEdit edit,
        CorrectionTarget? target = null, bool addCopy = false, bool legacyConfirmed = false)
    {
        var album = current.Album;
        if (edit.Used || Locked || edit.AlbumId != album.Id || edit.Correction != (target != null) ||
            !MatchesEditor(album, edit.Expected) || edit.Original != ExportBackup(album, current.GetSaveData()))
            throw new InvalidDataException("Η συλλογή άλλαξε ή η προεπισκόπηση έληξε. Χρειάζεται νέα επιβεβαίωση.");
        edit.Used = true;
        var candidate = StickerCorrectionService.Candidate(current, edit.Sources, target, addCopy, legacyConfirmed);
        await WriteVerifiedAsync(Key(album), edit.Expected, ExportBackup(album, candidate), "Η αλλαγή");
        current.LoadData(candidate);
    }
}
