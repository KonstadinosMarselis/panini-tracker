using System.Text.Json;
using System.Text.Json.Serialization;
using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;

namespace PaniniTracker.Web.Services;

public sealed partial class AlbumStorageService(BrowserStorageService browser)
{
    internal const string LegacyKey = "panini_save";
    private readonly Dictionary<string, string?> snapshots = new();
    private static readonly Lazy<Dictionary<string, int>> FifaPages = new(ReadFifaPages);
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static string Key(AlbumDefinition album)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(album.Id);
        return $"{LegacyKey}_{album.Id}";
    }

    internal bool Locked { get; set; }
    internal bool MatchesEditor(AlbumDefinition album, string? value) =>
        snapshots.TryGetValue(Key(album), out var expected) && expected == value;
    internal void Remember(AlbumDefinition album, string json) => snapshots[Key(album)] = json;

    private static Dictionary<string, int> ReadFifaPages()
    {
        return CollectionService.ParseAlbumList(AlbumCatalogService.ReadList(AlbumDefinition.Fifa))
            .ToDictionary(s => s.Code, s => s.Page!.Value);
    }

    // Dashboard reads never migrate data or change an editor's write snapshot.
    public async Task<SaveData?> PeekAsync(AlbumDefinition album)
    {
        var raw = await browser.ReadRawAsync(Key(album));
        if (raw != null) return Decode(album, raw, allowLegacy: false);
        if (album.Id == AlbumDefinition.Fifa.Id &&
            await browser.ReadRawAsync(LegacyKey) is string legacy)
            return Decode(album, legacy, allowLegacy: true);
        return null;
    }

    public async Task<SaveData?> LoadAsync(AlbumDefinition album)
    {
        if (Locked) throw new InvalidDataException("Η επεξεργασία έχει αποκλειστεί. Κατέβασε το αντίγραφο ανάκτησης πριν ανανεώσεις.");
        var key = Key(album);
        snapshots.Remove(key);
        var raw = await browser.ReadRawAsync(key);
        if (raw != null)
        {
            var data = Decode(album, raw, allowLegacy: false, out var expanded);
            if (expanded)
                await WriteAsync(album, data, raw);
            else
                snapshots[key] = raw;
            return data;
        }

        if (album.Id == AlbumDefinition.Fifa.Id &&
            await browser.ReadRawAsync(LegacyKey) is string legacy)
        {
            var data = Decode(album, legacy, allowLegacy: true);
            await WriteAsync(album, data, null);
            return data;
        }

        snapshots[key] = null;
        return null;
    }

    public bool TryRestoreSnapshot(AlbumDefinition album, out SaveData data)
    {
        var loaded = snapshots.TryGetValue(Key(album), out var raw);
        data = raw == null ? new SaveData() : Decode(album, raw, allowLegacy: false);
        return loaded;
    }

    public Task SaveAsync(AlbumDefinition album, SaveData data)
    {
        if (!snapshots.TryGetValue(Key(album), out var expected))
            throw new InvalidDataException("Η συλλογή δεν φορτώθηκε. Η αποθήκευση έχει αποκλειστεί.");
        return WriteAsync(album, data, expected);
    }

    private async Task WriteAsync(AlbumDefinition album, SaveData data, string? expected)
    {
        if (Locked) throw new InvalidDataException("Η επεξεργασία έχει αποκλειστεί. Κατέβασε το αντίγραφο ανάκτησης πριν ανανεώσεις.");
        var key = Key(album);
        var json = ExportBackup(album, data);
        if (!await browser.TryWriteAsync(key, expected, json))
            throw new InvalidDataException("Η συλλογή άλλαξε. Ανανεώστε τη σελίδα πριν συνεχίσετε.");

        // Exact readback covers the entire envelope and all five SaveData fields.
        if (await browser.ReadRawAsync(key) != json)
        {
            snapshots.Remove(key);
            throw new InvalidDataException("Δεν επιβεβαιώθηκε η εγγραφή. Ανανεώστε τη σελίδα.");
        }
        snapshots[key] = json;
    }

    public static string ExportBackup(AlbumDefinition album, SaveData data)
    {
        ValidateMetadata(data);
        var version = data.Metadata == null ? AlbumSaveData.BaseVersion : AlbumSaveData.CurrentVersion;
        return JsonSerializer.Serialize(new AlbumSaveData(album.Id, version, data));
    }

    private static void ValidateMetadata(SaveData data)
    {
        if (data.Metadata == null) return;
        var codes = data.All.ToHashSet();
        foreach (var (code, label) in data.Metadata)
        {
            if (!codes.Contains(code) || label == null || label.Group == "ΟΛΑ" ||
                (label.Group == null && label.Category == null) ||
                (label.Group != null && string.IsNullOrWhiteSpace(label.Group)) ||
                (label.Category != null && string.IsNullOrWhiteSpace(label.Category)))
                throw new InvalidDataException("Μη έγκυρη αντιστοίχιση ομάδας ή κατηγορίας.");
        }
    }

    public async Task<SaveData?> ImportBackupAsync(AlbumDefinition album, string json, Func<Task<bool>> confirm)
    {
        if (!TryRestoreSnapshot(album, out var saved))
            throw new InvalidDataException("Η συλλογή δεν φορτώθηκε.");
        var current = new CollectionService(album);
        current.LoadData(saved);
        var preview = PrepareBackup(album, current, json, "");
        if (preview.Expected != null && !await confirm())
        {
            preview.Cancel();
            return null;
        }
        return await RestoreAsync(album, current, preview);
    }

    // Only the two exact published layouts identify an untagged FIFA backup.
    // A tagged custom list remains authoritative even if it has the same size.
    private static bool NormalizeFifa(SaveData data, bool legacy)
    {
        var current = FifaPages.Value;
        var codes = data.All.ToHashSet();
        bool original = codes.Count == 979;
        bool recognized = (original || codes.Count == current.Count)
            && codes.Count == data.All.Count && data.Pages.Count == codes.Count
            && data.Owned.All(codes.Contains)
            && codes.All(code => (!original || !AlbumDefinition.IsCocaColaCode(code))
                && current.TryGetValue(code, out var expected)
                && data.Pages.TryGetValue(code, out var page) && page == expected);

        if (!recognized && legacy)
            throw new InvalidDataException("Η παλιά συλλογή δεν ταυτοποιήθηκε ως FIFA World Cup 2026. Δεν έγινε αντικατάσταση.");
        if (!recognized || !original) return false;

        foreach (var (code, page) in current.Where(p => AlbumDefinition.IsCocaColaCode(p.Key)))
        {
            data.All.Add(code);
            data.Pages.Add(code, page);
        }
        return true;
    }

    private static SaveData Decode(AlbumDefinition album, string json, bool allowLegacy) =>
        Decode(album, json, allowLegacy, out _);

    private static SaveData Decode(AlbumDefinition album, string json, bool allowLegacy, out bool expanded)
    {
        expanded = false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new JsonException();
            // Protect local saves against duplicate fields without adding the backup file size cap.
            CheckStructure(root, int.MaxValue);
            AlbumSaveData? envelope = null;
            var legacy = !root.TryGetProperty("Data", out var payload);
            if (legacy)
            {
                if (!allowLegacy || album.Id != AlbumDefinition.Fifa.Id)
                    throw new InvalidDataException("Δεν αναγνωρίστηκε η συλλογή για το ενεργό άλμπουμ.");
                payload = root;
            }
            else
            {
                envelope = root.Deserialize<AlbumSaveData>(Options)!;
                if (envelope.AlbumId != album.Id)
                    throw new InvalidDataException("Το αρχείο ανήκει σε διαφορετικό άλμπουμ.");
                if (envelope.SchemaVersion is not (AlbumSaveData.BaseVersion or AlbumSaveData.CurrentVersion))
                    throw new InvalidDataException("Μη υποστηριζόμενη έκδοση αρχείου.");
            }

            if (payload.ValueKind != JsonValueKind.Object ||
                !new[] { "All", "Owned", "Ignored", "Pages" }.All(p => payload.TryGetProperty(p, out _)))
                throw new JsonException();

            var data = envelope?.Data ?? payload.Deserialize<SaveData>(Options)!;
            if (!legacy && (!payload.TryGetProperty("Duplicates", out _) || data.Duplicates == null))
                throw new JsonException();
            data.Duplicates ??= new();
            if (data.All == null || data.Owned == null || data.Ignored == null || data.Pages == null ||
                data.All.Concat(data.Owned).Concat(data.Ignored).Any(string.IsNullOrWhiteSpace) ||
                data.Duplicates.Values.Any(n => n < 0) ||
                data.Duplicates.Values.Sum(n => (long)n) > int.MaxValue)
                throw new JsonException();

            var all = data.All.ToHashSet();
            var codes = all.Union(data.Duplicates.Keys).ToArray();
            if (codes.Select(c => c.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != codes.Length ||
                all.Count == 0 || all.Count != data.All.Count ||
                data.Owned.Distinct().Count() != data.Owned.Count ||
                data.Ignored.Distinct().Count() != data.Ignored.Count ||
                !all.IsSupersetOf(data.Owned) || data.Pages.Any(p => !all.Contains(p.Key) || p.Value < 0))
                throw new InvalidDataException("Ασυνεπείς ή επαναλαμβανόμενοι κωδικοί στη λίστα, στα αποκτημένα ή στις σελίδες.");

            bool expectsMetadata = envelope?.SchemaVersion == AlbumSaveData.CurrentVersion;
            if (expectsMetadata != payload.TryGetProperty("Metadata", out _) ||
                (expectsMetadata && data.Metadata == null))
                throw new JsonException();
            ValidateMetadata(data);

            if (album.Id == AlbumDefinition.Fifa.Id && data.Metadata == null)
                expanded = NormalizeFifa(data, legacy);
            return data;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Μη έγκυρο JSON ή ελλιπή δεδομένα συλλογής.", ex);
        }
    }
}
