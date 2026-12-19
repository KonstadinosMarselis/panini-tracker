using PaniniTracker.Core.Models;

namespace PaniniTracker.Core.Services;

public enum QuantityMode { Add, Remove, Copies }

/// <summary>One operation on one editor. No writes until validation and consent are complete.</summary>
public sealed class QuantityBatch
{
    private readonly CollectionService collection;
    private readonly QuantityMode mode;
    private readonly Dictionary<string, (long Before, long After, bool Owned)> changes = new();
    private readonly List<string> unknown = new();
    private readonly List<string> legacy = new();
    private bool applied;

    public IReadOnlyList<string> Unknown => unknown.AsReadOnly();
    public IReadOnlyList<string> Legacy => legacy.AsReadOnly();
    public int ValidCount { get; }

    internal QuantityBatch(CollectionService current, QuantityMode operation, IEnumerable<string> codes)
    {
        if (!Enum.IsDefined(operation)) throw new ArgumentOutOfRangeException(nameof(operation));
        collection = current;
        mode = operation;
        var entries = codes.Select(c => c.Trim().ToUpperInvariant()).ToArray();
        if (mode == QuantityMode.Copies)
            unknown.AddRange(entries.Where(code => !current.AllStickers.Contains(code)));
        foreach (var group in entries.GroupBy(c => c))
        {
            var code = group.Key;
            int count = mode == QuantityMode.Copies ? group.Count() : 1;
            if (!current.AllStickers.Contains(code))
            {
                if (mode == QuantityMode.Add) unknown.Add(code);
                continue;
            }

            var before = current.GetQuantity(code);
            bool owned = current.OwnedStickers.Contains(code);
            if (mode == QuantityMode.Remove && before == 0) continue;
            if (!owned && before > 0) legacy.Add(code);
            var after = mode == QuantityMode.Remove ? before - 1 : before + count;
            changes.Add(code, (before, after, owned));
            ValidCount = checked(ValidCount + count);
        }
        Validate();
    }

    private void Validate()
    {
        if (applied || collection.AllStickers.Count == 0)
            throw new InvalidDataException("Η ενέργεια δεν μπορεί να εφαρμοστεί. Έλεγξε τη λίστα του άλμπουμ.");

        // The existing save reader accepts at most Int32.MaxValue stored duplicates in total.
        long total = 0;
        foreach (int value in collection.DuplicateStickers.Values)
        {
            if (value < 0) throw new InvalidDataException("Υπάρχει αρνητική ποσότητα. Η συλλογή διατηρήθηκε.");
            total += value;
        }
        foreach (var (code, change) in changes)
        {
            if (!collection.AllStickers.Contains(code) || collection.GetQuantity(code) != change.Before ||
                collection.OwnedStickers.Contains(code) != change.Owned)
                throw new InvalidDataException("Οι ποσότητες άλλαξαν. Έλεγξε ξανά την ενέργεια.");
            total += Math.Max(0L, change.After - 1) - collection.DuplicateStickers.GetValueOrDefault(code);
        }
        if (total > int.MaxValue)
            throw new InvalidDataException("Η προσθήκη υπερβαίνει το υποστηριζόμενο πλήθος διπλών. Δεν έγινε καμία αλλαγή.");
    }

    public AddStickerResult Apply(bool validOnly = false, bool legacyConfirmed = false)
    {
        Validate();
        if (mode == QuantityMode.Copies && (ValidCount == 0 || unknown.Count > 0 && !validOnly))
            throw new InvalidDataException("Απαιτούνται έγκυροι κωδικοί και επιβεβαίωση για την παράλειψη άγνωστων κωδικών.");
        if (legacy.Count > 0 && !legacyConfirmed)
            throw new InvalidDataException("Απαιτείται επιβεβαίωση για τα παλιά αντίτυπα.");

        applied = true;
        var result = new AddStickerResult { Unknown = unknown.Count };
        if (mode == QuantityMode.Add) collection.IgnoredCodes.UnionWith(unknown);
        foreach (var (code, change) in changes)
        {
            if (change.After == 0) collection.OwnedStickers.Remove(code);
            else collection.OwnedStickers.Add(code);
            if (change.After <= 1) collection.DuplicateStickers.Remove(code);
            else collection.DuplicateStickers[code] = checked((int)(change.After - 1));
            if (mode != QuantityMode.Remove && change.Before == 0) result.Added++;
        }
        if (mode != QuantityMode.Remove) result.Duplicates = ValidCount - result.Added;
        return result;
    }
}
