using System.Text.Json;
using System.Text.Json.Serialization;
using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;

namespace PaniniTracker.Web.Services;

public sealed class AlbumStorageService(BrowserStorageService browser)
{
    private const string LegacyKey = "panini_save";
    private readonly Dictionary<string, string?> snapshots = new();
    private static readonly Lazy<Dictionary<string, int>> FifaPages = new(ReadFifaPages);
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static string Key(AlbumDefinition album)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(album.Id);
        return $"{LegacyKey}_{album.Id}";
    }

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
        var key = Key(album);
        snapshots.Remove(key);
        var raw = await browser.ReadRawAsync(key);
        if (raw != null)
        {
            var data = Decode(album, raw, allowLegacy: false);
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
        var data = Decode(album, json, allowLegacy: true);
        if (!snapshots.TryGetValue(Key(album), out var current))
            throw new InvalidDataException("Η συλλογή δεν φορτώθηκε.");
        if (current != null && !await confirm())
            return null;
        await WriteAsync(album, data, current);
        return data;
    }

    private static SaveData Decode(AlbumDefinition album, string json, bool allowLegacy)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new JsonException();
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

            bool expectsMetadata = envelope?.SchemaVersion == AlbumSaveData.CurrentVersion;
            if (expectsMetadata != payload.TryGetProperty("Metadata", out _) ||
                (expectsMetadata && data.Metadata == null))
                throw new JsonException();
            ValidateMetadata(data);

            if (legacy)
            {
                var pages = FifaPages.Value;
                if (!pages.Keys.ToHashSet().SetEquals(data.All) || data.All.Count != pages.Count ||
                    data.Pages.Count != pages.Count || pages.Any(p => data.Pages.GetValueOrDefault(p.Key) != p.Value) ||
                    !data.Owned.All(pages.ContainsKey))
                    throw new InvalidDataException("Η παλιά συλλογή δεν ταυτοποιήθηκε ως FIFA World Cup 2026. Δεν έγινε αντικατάσταση.");
            }
            return data;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Μη έγκυρο JSON ή ελλιπή δεδομένα συλλογής.", ex);
        }
    }
}
