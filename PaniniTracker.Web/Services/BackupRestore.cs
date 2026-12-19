using Microsoft.JSInterop;
using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PaniniTracker.Web.Services;

public sealed partial class AlbumStorageService
{
    public bool CanEdit(AlbumDefinition album) => !Locked && snapshots.ContainsKey(Key(album));

    public const int BackupLimit = 5 * 1024 * 1024;
    private const int EntryLimit = 100_000;

    public static string BackupName(AlbumDefinition album, DateTime localTime) =>
        $"panini_{Regex.Replace(album.Id, "[^a-zA-Z0-9_-]", "_")}_{localTime:yyyy-MM-dd_HHmmss}.json";

    internal static void CheckStructure(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            if (value.GetArrayLength() > EntryLimit) throw new InvalidDataException("Πάρα πολλές εγγραφές στο αντίγραφο.");
            foreach (var item in value.EnumerateArray()) CheckStructure(item);
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>();
            foreach (var field in value.EnumerateObject())
            {
                if (!names.Add(field.Name) || string.IsNullOrWhiteSpace(field.Name))
                    throw new InvalidDataException("Κενό ή επαναλαμβανόμενο πεδίο στο αντίγραφο.");
                if (names.Count > EntryLimit) throw new InvalidDataException("Πάρα πολλές εγγραφές στο αντίγραφο.");
                CheckStructure(field.Value);
            }
        }
    }

    private static InvalidDataException Foreign(string? name) =>
        new("Το αντίγραφο ασφαλείας αφορά διαφορετικό άλμπουμ." +
            (name == null ? " Άγνωστο αναγνωριστικό." : $" Αναγνωρίστηκε το {name}."));

    public BackupPreview PrepareBackup(AlbumDefinition album, CollectionService current, string json, string fileName)
    {
        if (!snapshots.TryGetValue(Key(album), out var expected))
            throw new InvalidDataException("Η συλλογή δεν φορτώθηκε. Ανανέωσε τη σελίδα.");
        return InspectBackup(album, current, json, fileName, expected);
    }

    internal BackupPreview InspectBackup(AlbumDefinition album, CollectionService current, string json, string fileName, string? expected)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("Το αρχείο είναι κενό.");
        if (Encoding.UTF8.GetByteCount(json) > BackupLimit)
            throw new InvalidDataException("Το αντίγραφο υπερβαίνει τα 5 MB.");
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
            if (root.TryGetProperty("Albums", out _) || root.TryGetProperty("FileType", out _))
                throw new InvalidDataException("Για ενιαίο αντίγραφο επίλεξε «Επαναφορά πολλαπλών άλμπουμ».");
            CheckStructure(root);
            int? version = null;
            if (root.TryGetProperty("Data", out _))
            {
                if (!root.TryGetProperty("AlbumId", out var id) || id.ValueKind != JsonValueKind.String ||
                    !root.TryGetProperty("SchemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number ||
                    !schema.TryGetInt32(out var number)) throw new JsonException();
                version = number;
                if (id.GetString() != album.Id) throw Foreign(new AlbumCatalogService(this).Find(id.GetString())?.Name);
                if (number is not (AlbumSaveData.BaseVersion or AlbumSaveData.CurrentVersion))
                    throw new InvalidDataException($"Δεν υποστηρίζεται η έκδοση {number} του αντιγράφου.");
            }

            // Untagged files must pass the existing exact FIFA layout check first.
            var source = version == null ? AlbumDefinition.Fifa : album;
            var data = Decode(source, json, true, out var expanded);
            if (source.Id != album.Id) throw Foreign(source.Name);
            var all = data.All.ToHashSet();
            if (all.Count == 0 || all.Count != data.All.Count ||
                data.Owned.Distinct().Count() != data.Owned.Count ||
                data.Ignored.Distinct().Count() != data.Ignored.Count ||
                !all.IsSupersetOf(data.Owned) || data.Pages.Any(p => !all.Contains(p.Key) || p.Value < 0))
                throw new InvalidDataException("Ασυνεπείς ή επαναλαμβανόμενοι κωδικοί στη λίστα, στα αποκτημένα ή στις σελίδες.");

            return new BackupPreview(album, fileName, version, expanded, current, data, expected);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            throw new InvalidDataException("Μη έγκυρο JSON, υπερβολικό βάθος ή ελλιπή πεδία.", ex);
        }
    }

    public async Task<SaveData> RestoreAsync(AlbumDefinition album, CollectionService current, BackupPreview preview)
    {
        var key = Key(album);
        if (Locked || !preview.Consume() || album.Id != preview.AlbumId ||
            !snapshots.TryGetValue(key, out var expected) || expected != preview.Expected ||
            preview.Original != ExportBackup(album, current.GetSaveData()))
            throw new InvalidDataException("Η συλλογή άλλαξε ή η προεπισκόπηση έληξε. Επίλεξε ξανά το αρχείο για νέα σύγκριση.");

        // Materialize the exact, immutable payload before touching storage.
        var restored = JsonSerializer.Deserialize<AlbumSaveData>(preview.Payload, Options)!.Data;
        await WriteVerifiedAsync(key, expected, preview.Payload, "Η επαναφορά");
        return restored;
    }

    private async Task WriteVerifiedAsync(string key, string? expected, string payload, string operation)
    {
        try
        {
            if (!await browser.TryWriteAsync(key, expected, payload))
                throw new InvalidDataException("Η αποθηκευμένη συλλογή άλλαξε. Ανανέωσε τη σελίδα και κάνε νέα σύγκριση.");
            if (await browser.ReadRawAsync(key) == payload)
            {
                snapshots[key] = payload;
                return;
            }
        }
        catch (JSException) { /* Check whether the write took effect before reporting failure. */ }

        try
        {
            var actual = await browser.ReadRawAsync(key);
            if (actual == payload && expected != null && actual != expected)
            {
                // Never overwrite an intervening edit during rollback.
                await browser.TryWriteAsync(key, payload, expected);
                actual = await browser.ReadRawAsync(key);
            }
            if (actual == expected)
                throw new InvalidDataException($"{operation} απέτυχε. Το προηγούμενο αντίγραφο διατηρήθηκε. Έλεγξε τον διαθέσιμο χώρο και τα δικαιώματα.");
        }
        catch (JSException) { }
        snapshots.Remove(key);
        throw new InvalidDataException("Δεν επιβεβαιώθηκε η κατάσταση της αποθήκευσης. Κράτησε αντίγραφο της συλλογής στη μνήμη και ανανέωσε τη σελίδα πριν συνεχίσεις.");
    }
}
