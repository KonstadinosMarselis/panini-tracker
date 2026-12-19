using PaniniTracker.Core.Models;

namespace PaniniTracker.Core.Services;

public enum TradeKind { Missing, Duplicates, Owned, Trade }

public record TradeOptions(TradeKind Kind, bool Basic = true, bool Rare = true, bool SuperRare = true,
    bool Title = true, bool Group = false, bool Quantities = true, bool Counts = true,
    string Separator = ", ", bool ByPage = false);

public record TradeList(string Text, string Csv, int Count, long Available, string Message);

public static class TradeListService
{
    private record Entry(string Code, string Team, string Category, string Edition, int? Page,
        long Physical, int Available, string Status);

    public const string Basic = "Βασικά";

    public static TradeList Create(AlbumDefinition album, CollectionService collection, TradeOptions options,
        IReadOnlySet<string>? filteredCodes = null)
    {
        var trade = options.Kind == TradeKind.Trade;
        var entries = new List<Entry>();
        foreach (var row in collection.GetAllRows("", "ΟΛΑ", options.ByPage ? "Σελίδα" : "Κωδικός"))
        {
            var code = row.Code;
            if (filteredCodes != null && !filteredCodes.Contains(code)) continue;
            var category = collection.CategoryOf(code) ?? "";
            var extra = album.HasExtras && StickerEdition.IsExtra(category);
            var edition = extra ? category : Basic;
            if (!(edition switch
            {
                StickerEdition.Rare => options.Rare,
                StickerEdition.SuperRare => options.SuperRare,
                _ => options.Basic
            })) continue;

            var physical = collection.GetQuantity(code);
            var available = collection.AvailableDuplicates(code);
            var status = options.Kind switch
            {
                TradeKind.Missing when physical == 0 => "Ελλείψεις",
                TradeKind.Owned when physical > 0 => "Αποκτημένα",
                TradeKind.Duplicates when available > 0 => "Διαθέσιμα διπλά",
                TradeKind.Trade when physical == 0 => "Ψάχνω",
                TradeKind.Trade when available > 0 => "Διαθέτω",
                _ => null
            };
            if (status == null) continue;
            var group = collection.GetGroup(code);
            if (album.Id == AlbumDefinition.Fifa.Id && group == "FWC" && category == "") category = group;
            entries.Add(new(code, TeamNames.Display(album, group), category, edition,
                extra ? null : row.Page, physical, available, status));
        }

        string message = "";
        if (entries.Count == 0)
        {
            message = !options.Basic && !options.Rare && !options.SuperRare ? "Επίλεξε τουλάχιστον μία κατηγορία."
                : filteredCodes != null ? "Δεν υπάρχουν αποτελέσματα με αυτά τα φίλτρα."
                : options.Kind switch
                {
                    TradeKind.Missing => "Δεν υπάρχουν ελλείψεις στις επιλεγμένες κατηγορίες.",
                    TradeKind.Duplicates => "Δεν υπάρχουν διαθέσιμα διπλά στις επιλεγμένες κατηγορίες.",
                    TradeKind.Owned => "Δεν υπάρχουν αποκτημένα στις επιλεγμένες κατηγορίες.",
                    _ => "Δεν υπάρχουν ελλείψεις ή διαθέσιμα διπλά στις επιλεγμένες κατηγορίες."
                };
            return new("", "", 0, 0, message);
        }
        if (trade && entries.All(e => e.Physical > 0)) message = "Δεν υπάρχουν ελλείψεις στην επιλογή.";
        if (trade && entries.All(e => e.Available == 0)) message = "Δεν υπάρχουν διαθέσιμα διπλά στην επιλογή.";
        return new(FormatText(album.Name, entries, options), FormatCsv(entries), entries.Count,
            entries.Sum(e => (long)e.Available), message);
    }

    private static string FormatText(string title, List<Entry> entries, TradeOptions options)
    {
        string Codes(IEnumerable<Entry> rows) => string.Join(options.Separator, rows.Select(e =>
        {
            var quantity = options.Kind == TradeKind.Owned ? e.Physical : e.Available;
            return options.Quantities && quantity > 1 ? $"{e.Code} (×{quantity})" : e.Code;
        }));

        var blocks = new List<string>();
        if (options.Title) blocks.Add(title);
        foreach (var edition in new[] { Basic, StickerEdition.Rare, StickerEdition.SuperRare })
        foreach (var section in entries.Where(e => e.Edition == edition).GroupBy(e => e.Status)
                     .OrderBy(g => g.Key == "Διαθέτω"))
        {
            var heading = section.Key;
            if (options.Kind == TradeKind.Owned && options.Quantities) heading += " · συνολική ποσότητα";
            if (edition != Basic) heading = options.Kind == TradeKind.Trade
                ? $"{edition} που {heading.ToLowerInvariant()}" : $"{edition} · {heading}";
            if (options.Counts) heading += section.Count() == 1 ? " (1 κωδικός)" : $" ({section.Count()} κωδικοί)";
            var body = options.Group
                ? string.Join("\n\n", section.GroupBy(e => e.Team != "" ? e.Team : e.Category != "" ? e.Category : "Λοιπά")
                    .Select(g => $"{g.Key}\n{Codes(g)}"))
                : Codes(section);
            blocks.Add(heading + (options.Group ? ":\n\n" : ":\n") + body);
        }
        return string.Join("\n\n", blocks);
    }

    private static string Field(string value)
    {
        var first = value.SkipWhile(c => char.IsWhiteSpace(c) || char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format).FirstOrDefault();
        if ("=+-@＝＋－＠".Contains(first) || value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n'))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string FormatCsv(IEnumerable<Entry> entries) =>
        "Κωδικός;Ομάδα;Κατηγορία;Έκδοση;Σελίδα;Κατάσταση;Συνολική φυσική ποσότητα;Διαθέσιμα διπλά\r\n" +
        string.Join("\r\n", entries.Select(e =>
            $"{Field(e.Code)};{Field(e.Team)};{Field(e.Category)};{Field(e.Edition)};{e.Page};{Field(e.Status)};{e.Physical};{e.Available}"));
}
