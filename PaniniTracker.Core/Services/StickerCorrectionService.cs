using PaniniTracker.Core.Models;

namespace PaniniTracker.Core.Services;

public enum Recognition { Unknown, Missing, Owned }

public record CorrectionTarget(string Code, string Team, string Category, int? Page,
    string Edition, long Quantity, int Available, bool Legacy);

public static class StickerCorrectionService
{
    private static string? Match(CollectionService collection, string input)
    {
        var code = input.Trim().ToUpperInvariant();
        return code.Length > 0 && code.All(char.IsAsciiLetterOrDigit) &&
            collection.AllStickers.Contains(code) ? code : null;
    }

    public static Recognition Check(CollectionService collection, string input) =>
        Match(collection, input) is not string code ? Recognition.Unknown :
        collection.GetQuantity(code) > 0 ? Recognition.Owned : Recognition.Missing;

    public static CorrectionTarget? Inspect(CollectionService collection, string input)
    {
        if (Match(collection, input) is not string code) return null;
        var category = collection.CategoryOf(code) ?? "";
        var extra = collection.Album.HasExtras && StickerEdition.IsExtra(category);
        var quantity = collection.GetQuantity(code);
        return new(code, TeamNames.Display(collection.Album, collection.GetGroup(code)), category,
            !extra && collection.StickerPages.TryGetValue(code, out var page) ? page : null,
            extra ? category : "Βασικό", quantity, collection.AvailableDuplicates(code),
            quantity > 0 && !collection.OwnedStickers.Contains(code));
    }

    // Generate a bounded neighbourhood, independent of the size of the album.
    public static string[] Suggest(CollectionService collection, string input)
    {
        if (Match(collection, input) is string exact) return [exact];
        var s = input.Trim().ToUpperInvariant();
        if (s.Length is < 2 or > 32 || !s.All(char.IsAsciiLetterOrDigit)) return [];
        var candidates = new Dictionary<string, int>();
        void Offer(string code, int rank)
        {
            if (collection.AllStickers.Contains(code) && rank < candidates.GetValueOrDefault(code, int.MaxValue))
                candidates[code] = rank;
        }
        var numeric = s.All(char.IsAsciiDigit);
        for (int i = 0; i < s.Length; i++)
        {
            bool repeated = i > 0 && s[i] == s[i - 1];
            if (repeated || !numeric && char.IsAsciiLetter(s[i]) && s.Length >= 4)
                Offer(s.Remove(i, 1), repeated ? 1 : 2);
            if (numeric) continue;
            if (i > 0 && char.IsAsciiLetter(s[i]) && char.IsAsciiLetter(s[i - 1]))
                Offer(s[..(i - 1)] + s[i] + s[i - 1] + s[(i + 1)..], 0);
            if (s[i] is 'O' or 'I')
                Offer(s[..i] + (s[i] == 'O' ? "0" : "1") + s[(i + 1)..], 2);
        }
        if (!numeric && s.Length >= 3)
        {
            // Keep the numeric suffix intact. Never round an out-of-range number.
            for (int i = 0; i <= s.Length && (i == 0 || char.IsAsciiLetter(s[i - 1])); i++)
                for (char letter = 'A'; letter <= 'Z'; letter++)
                    Offer(s.Insert(i, letter.ToString()), 3);
        }
        return candidates.OrderBy(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal)
            .Take(3).Select(p => p.Key).ToArray();
    }

    public static string[] Filter(CollectionService collection, string search, Recognition? status = null)
    {
        var query = search.Trim();
        return collection.IgnoredCodes.Where(code => code.Contains(query, StringComparison.OrdinalIgnoreCase)
            && (status == null || Check(collection, code) == status)).Order(StringComparer.Ordinal).ToArray();
    }

    public static string Text(AlbumDefinition album, IReadOnlyList<string> codes) =>
        codes.Count == 0 ? "" : $"{album.Name}\n\nΜη αναγνωρισμένοι κωδικοί ({codes.Count}):\n\n" + string.Join("\n", codes);

    public static SaveData Candidate(CollectionService current, IReadOnlyList<string> sources,
        CorrectionTarget? target, bool addCopy, bool legacyConfirmed)
    {
        if (sources.Count == 0 || sources.Any(code => !current.IgnoredCodes.Contains(code)) ||
            (target == null && addCopy))
            throw new InvalidDataException("Οι εγγραφές άλλαξαν. Έλεγξε ξανά την επιλογή.");
        var copy = new CollectionService(current.Album);
        copy.LoadData(current.GetSaveData());
        if (target != null)
        {
            if (sources.Count != 1 || Inspect(current, target.Code) != target)
                throw new InvalidDataException("Ο κωδικός ή η ποσότητα άλλαξε. Έλεγξε ξανά τη διόρθωση.");
            if (target.Quantity == 0 || addCopy)
            {
                if (target.Legacy && !legacyConfirmed)
                    throw new InvalidDataException("Απαιτείται επιβεβαίωση για τα παλιά αντίτυπα.");
                if (!copy.ChangeQuantity(target.Code, 1))
                    throw new InvalidDataException("Δεν επιτρέπεται η προσθήκη άλλου αντιτύπου.");
            }
        }
        copy.IgnoredCodes.ExceptWith(sources);
        return copy.GetSaveData();
    }
}
