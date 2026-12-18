using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;
using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;

namespace PaniniTracker.Web.Services;

public sealed record BackupAppearance(string? Theme, string? View);
internal sealed record MultiEnvelope(string FileType, int Version, DateTimeOffset CreatedAt,
    JsonElement[] Albums, BackupAppearance? Appearance);

public sealed class AlbumChoice
{
    internal AlbumChoice(string id, AlbumDefinition? album) { Id = id; Album = album; }
    public string Id { get; }
    public AlbumDefinition? Album { get; }
    public string Name => Album?.Name ?? Id;
    public string? Error { get; internal set; }
    public BackupPreview? Preview { get; internal set; }
    public bool Exists => CurrentJson != null;
    public bool Valid => Error == null && Preview != null;
    internal string? CurrentJson, Raw, Legacy;
    internal string Key => AlbumStorageService.Key(Album!);
}

public sealed class MultiPreview
{
    internal MultiPreview(List<AlbumChoice> rows, DateTimeOffset? created, BackupAppearance? appearance)
    {
        Rows = rows.AsReadOnly();
        Created = created;
        Appearance = appearance;
    }
    public IReadOnlyList<AlbumChoice> Rows { get; }
    public DateTimeOffset? Created { get; }
    public BackupAppearance? Appearance { get; }
    private int consumed;
    internal bool Consume() => Interlocked.Exchange(ref consumed, 1) == 0;
    public void Cancel() => Consume();
}

public sealed record MultiResult(IReadOnlyList<string> Albums, string? PreferenceError);
public sealed class MultiAlbumBackupService(AlbumStorageService storage, BrowserStorageService browser,
    AlbumCatalogService catalog, CollectionEditQueue edits, ThemeService theme, CollectionViewPreference view)
{
    public const int Limit = 2 * AlbumStorageService.BackupLimit;
    public const int Version = 1;
    private const string Kind = "panini-multi-album";
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 18
    };

    public string? Recovery { get; private set; }
    public string? LockReason { get; private set; }
    public static string Filename(string scope) => $"panini_{scope}_{DateTime.Now:yyyy-MM-dd_HHmmss}.json";

    private async Task<BackupAppearance?> Preferences()
    {
        var t = await theme.StoredAsync();
        var v = await view.StoredAsync();
        return t == null && v == null ? null : new(t, v);
    }

    private static void CheckSize(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > Limit)
            throw new InvalidDataException("Το ενιαίο αντίγραφο υπερβαίνει τα 10 MB. Χρησιμοποίησε μικρότερες επιλογές.");
    }

    private static MultiEnvelope Parse(string json)
    {
        CheckSize(json);
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 18 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
            if (root.TryGetProperty("Data", out _) || root.TryGetProperty("All", out _))
                throw new InvalidDataException("Μεμονωμένο αντίγραφο. Άνοιξε το αντίστοιχο άλμπουμ και επίλεξε «Εισαγωγή αντιγράφου JSON».");
            var fields = root.EnumerateObject().Select(x => x.Name).ToArray();
            if (fields.Length != fields.Distinct().Count() ||
                !root.TryGetProperty("Albums", out var albums) || albums.ValueKind != JsonValueKind.Array ||
                albums.GetArrayLength() is 0 or > 100_000) throw new JsonException();
            if (root.TryGetProperty("Appearance", out var appearance))
                AlbumStorageService.CheckStructure(appearance);
            var file = root.Deserialize<MultiEnvelope>(Options)!;
            if (file.FileType != Kind || file.CreatedAt == default) throw new JsonException();
            if (file.Version != Version) throw new InvalidDataException("Μη υποστηριζόμενη έκδοση ενιαίου αντιγράφου.");
            if (file.Appearance is { } prefs &&
                ((prefs.Theme == null && prefs.View == null) ||
                (prefs.Theme != null && !ThemeService.Options.Contains(prefs.Theme)) ||
                (prefs.View != null && !CollectionViewPreference.IsValid(prefs.View))))
                throw new InvalidDataException("Μη έγκυρες ρυθμίσεις εμφάνισης στο ενιαίο αντίγραφο.");
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in file.Albums)
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                foreach (var id in item.EnumerateObject().Where(p => p.Name == "AlbumId"))
                    if (id.Value.ValueKind == JsonValueKind.String && !ids.Add(id.Value.GetString()!))
                        throw new InvalidDataException("Το αρχείο περιέχει επαναλαμβανόμενο AlbumId.");
            }
            return file;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("Μη έγκυρο ενιαίο αντίγραφο ή κενή λίστα άλμπουμ.", ex);
        }
    }

    // Only reject an identifiable foreign catalogue. A custom list is authoritative.
    private readonly Dictionary<string, HashSet<string>> defaults = new();
    private void CheckIdentity(AlbumDefinition album, string json)
    {
        var data = JsonSerializer.Deserialize<AlbumSaveData>(json)!.Data;
        foreach (var other in catalog.Albums.Where(a => a.Id != album.Id && a.ListResource != null))
        {
            if (!defaults.TryGetValue(other.Id, out var codes))
            {
                var collection = new CollectionService(other);
                collection.ImportAlbumList(AlbumCatalogService.ReadList(other));
                defaults[other.Id] = codes = collection.AllStickers;
            }
            if (codes.SetEquals(data.All) || (other.Id == AlbumDefinition.Fifa.Id &&
                codes.Where(c => !AlbumDefinition.IsCocaColaCode(c)).ToHashSet().SetEquals(data.All)))
                throw new InvalidDataException($"Οι κωδικοί ανήκουν στο {other.Name}.");
        }
    }

    private async Task<AlbumChoice> Inspect(string id, string? incoming, string? editing)
    {
        var album = catalog.Find(id);
        var row = new AlbumChoice(id, album);
        if (album is not { IsAvailable: true })
        {
            row.Error = "Άγνωστο ή μη διαθέσιμο άλμπουμ.";
            return row;
        }
        try
        {
            row.Raw = await browser.ReadRawAsync(row.Key);
            if (editing == id && !storage.MatchesEditor(album, row.Raw))
                throw new InvalidDataException("Η ανοιχτή συλλογή άλλαξε σε άλλη καρτέλα. Ανανέωσε τη σελίδα.");
            if (row.Raw == null && id == AlbumDefinition.Fifa.Id)
                row.Legacy = await browser.ReadRawAsync(AlbumStorageService.LegacyKey);
            var current = new CollectionService(album);
            if ((row.Raw ?? row.Legacy) is string saved)
            {
                var inspected = storage.InspectBackup(album, current, saved, "", row.Raw);
                if (row.Raw != null && inspected.Version == null)
                    throw new InvalidDataException("Μη έγκυρη τοπική μορφή άλμπουμ.");
                row.CurrentJson = inspected.Payload;
                CheckIdentity(album, inspected.Payload);
                current.LoadData(JsonSerializer.Deserialize<AlbumSaveData>(inspected.Payload)!.Data);
            }
            else if (incoming == null)
            {
                row.Error = "Δεν υπάρχει αποθηκευμένη συλλογή.";
                return row;
            }
            row.Preview = storage.InspectBackup(album, current, incoming ?? row.CurrentJson!, "", row.Raw);
            if (row.Preview.Version == null) throw new InvalidDataException("Λείπει η έκδοση του άλμπουμ.");
            CheckIdentity(album, row.Preview.Payload);
            if (Encoding.UTF8.GetByteCount(row.Preview.Payload) > AlbumStorageService.BackupLimit)
                throw new InvalidDataException("Η συλλογή υπερβαίνει τα 5 MB.");
        }
        catch (Exception ex) when (ex is InvalidDataException or JSException or JsonException or ArgumentException)
        {
            row.Error = ex is InvalidDataException ? ex.Message : "Αποτυχία ανάγνωσης ή επικύρωσης της συλλογής.";
        }
        return row;
    }

    public async Task<MultiPreview> ListAsync(string? editing = null)
    {
        var rows = new List<AlbumChoice>();
        foreach (var album in catalog.Albums.Where(x => x.IsAvailable))
            rows.Add(await Inspect(album.Id, null, editing));
        return new(rows, null, null);
    }

    public async Task<MultiPreview> PreviewAsync(string json, string? editing = null)
    {
        var file = Parse(json);
        var rows = new List<AlbumChoice>();
        foreach (var item in file.Albums)
        {
            var id = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("AlbumId", out var prop)
                && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;
            rows.Add(string.IsNullOrWhiteSpace(id)
                ? new AlbumChoice("Χωρίς αναγνωριστικό", null) { Error = "Λείπει έγκυρο AlbumId." }
                : await Inspect(id, item.GetRawText(), editing));
        }
        return new(rows, file.CreatedAt, file.Appearance);
    }

    private static AlbumChoice[] Select(MultiPreview preview, IEnumerable<string> selected)
    {
        var ids = selected.ToHashSet();
        var rows = preview.Rows.Where(r => ids.Contains(r.Id)).ToArray();
        if (rows.Length == 0 || rows.Length != ids.Count || rows.Any(r => !r.Valid))
            throw new InvalidDataException("Επίλεξε τουλάχιστον μία έγκυρη συλλογή.");
        return rows;
    }

    private static string? Pack(AlbumChoice[] rows, BackupAppearance? prefs)
    {
        var albums = rows.Where(r => r.Exists)
            .Select(r => JsonSerializer.Deserialize<JsonElement>(r.CurrentJson!)).ToArray();
        if (albums.Length == 0) return null;
        var json = JsonSerializer.Serialize(new MultiEnvelope(Kind, Version, DateTimeOffset.UtcNow, albums, prefs), Options);
        CheckSize(json);
        return json;
    }

    private async Task CheckCurrent(AlbumChoice row)
    {
        if (await browser.ReadRawAsync(row.Key) != row.Raw ||
            (row.Raw == null && row.Id == AlbumDefinition.Fifa.Id &&
             await browser.ReadRawAsync(AlbumStorageService.LegacyKey) != row.Legacy))
            throw new InvalidDataException($"Η συλλογή {row.Name} άλλαξε. Άνοιξε ξανά την προεπισκόπηση.");
    }

    public async Task<string> ExportAsync(MultiPreview preview, IEnumerable<string> selected, bool preferences)
    {
        var rows = Select(preview, selected);
        foreach (var row in rows) await CheckCurrent(row);
        return Pack(rows, preferences ? await Preferences() : null)
            ?? throw new InvalidDataException("Δεν υπάρχει αποθηκευμένη συλλογή για λήψη.");
    }

    public async Task<MultiResult> RestoreAsync(MultiPreview preview, IEnumerable<string> selected,
        bool applyTheme, bool applyView, Func<bool>? stillActive = null)
    {
        var rows = Select(preview, selected);
        if (!preview.Created.HasValue || !preview.Consume())
            throw new InvalidDataException("Η προεπισκόπηση έληξε.");
        string? warning = null;
        await edits.RunAsync(async () =>
        {
            if (storage.Locked || stillActive?.Invoke() == false)
                throw new InvalidDataException("Η επαναφορά έχει αποκλειστεί.");
            // Payloads and originals are immutable serialized strings from the validated preview.
            var recovery = Pack(rows, null);
            foreach (var row in rows) await CheckCurrent(row);
            var attempted = new List<AlbumChoice>();
            try
            {
                foreach (var row in rows)
                {
                    if (stillActive?.Invoke() == false) throw new InvalidDataException("Η σελίδα άλλαξε.");
                    var payload = row.Preview!.Payload;
                    if (payload == row.Raw) continue;
                    attempted.Add(row);
                    if (!await browser.TryWriteAsync(row.Key, row.Raw, payload))
                    {
                        attempted.Remove(row);
                        throw new InvalidDataException($"Η συλλογή {row.Name} άλλαξε.");
                    }
                    if (await browser.ReadRawAsync(row.Key) != payload)
                        throw new InvalidDataException($"Δεν επιβεβαιώθηκε η εγγραφή για {row.Name}.");
                }
                foreach (var row in rows)
                    if (await browser.ReadRawAsync(row.Key) != row.Preview!.Payload ||
                        (row.Raw == null && row.Id == AlbumDefinition.Fifa.Id &&
                         await browser.ReadRawAsync(AlbumStorageService.LegacyKey) != row.Legacy))
                        throw new InvalidDataException($"Η συλλογή {row.Name} άλλαξε.");
            }
            catch (Exception ex)
            {
                var uncertain = await Rollback(attempted);
                if (uncertain.Count > 0)
                {
                    Recovery = recovery;
                    storage.Locked = true;
                    LockReason = $"Δεν επιβεβαιώθηκε η αποκατάσταση για {string.Join(", ", uncertain)}. " +
                        "Η επεξεργασία αποκλείστηκε. Έλεγξε τις συλλογές πριν συνεχίσεις.";
                    throw new InvalidDataException(LockReason, ex);
                }
                throw new InvalidDataException((ex is InvalidDataException ? ex.Message : "Αποτυχία εγγραφής. Έλεγξε τον χώρο αποθήκευσης.") +
                    " Δεν διατηρήθηκαν αλλαγές της επαναφοράς. Κάνε νέα σύγκριση.", ex);
            }
            foreach (var row in rows) storage.Remember(row.Album!, row.Preview!.Payload);
            var failures = new List<string>();
            if (applyTheme && preview.Appearance?.Theme is string t)
            {
                try
                {
                    await theme.SelectAsync(t);
                    if (!theme.Saved || await theme.StoredAsync() != t) failures.Add("θέμα");
                }
                catch (JSException) { failures.Add("θέμα"); }
            }
            if (applyView && preview.Appearance?.View is string v)
            {
                try
                {
                    await view.SaveAsync(v == "grid");
                    if (await view.StoredAsync() != v) failures.Add("προβολή");
                }
                catch (JSException) { failures.Add("προβολή"); }
            }
            if (failures.Count > 0)
                warning = $"Δεν επιβεβαιώθηκε η αποθήκευση για {string.Join(", ", failures)}.";
        });
        return new(rows.Select(x => x.Id).ToArray(), warning);
    }

    private async Task<List<string>> Rollback(List<AlbumChoice> attempted)
    {
        var uncertain = new List<string>();
        foreach (var row in attempted.AsEnumerable().Reverse())
        {
            try
            {
                var actual = await browser.ReadRawAsync(row.Key);
                if (actual == row.Raw) continue;
                if (actual == row.Preview!.Payload)
                {
                    if (row.Raw == null) await browser.RemoveIfCurrentAsync(row.Key, actual);
                    else await browser.TryWriteAsync(row.Key, actual, row.Raw);
                    if (await browser.ReadRawAsync(row.Key) == row.Raw) continue;
                }
            }
            catch (Exception) { /* Continue restoring remaining keys. */ }
            uncertain.Add(row.Name);
        }
        return uncertain;
    }
}
