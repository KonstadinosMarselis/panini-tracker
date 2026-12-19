using PaniniTracker.Core.Models;
using PaniniTracker.Core.Services;

namespace PaniniTracker.Web.Services;

public sealed record BackupMetric(string Label, string Current, string Incoming);
public sealed record BackupWarning(string Title, string[] Details);

public sealed class BackupPreview
{
    internal string? Expected { get; }
    internal string Original { get; }
    internal string Payload { get; }
    private int consumed;
    internal bool Consume() => Interlocked.Exchange(ref consumed, 1) == 0;
    public void Cancel() => Consume();

    public string FileName { get; }
    public string AlbumId { get; }
    public string AlbumName { get; }
    public int? Version { get; }
    public bool Expanded { get; }
    public BackupMetric Available { get; }
    public IReadOnlyList<BackupMetric> Metrics { get; }
    public IReadOnlyList<BackupWarning> Warnings { get; }

    internal BackupPreview(AlbumDefinition album, string fileName, int? version, bool expanded,
        CollectionService current, SaveData data, string? expected)
    {
        FileName = fileName;
        AlbumId = album.Id;
        AlbumName = album.Name;
        Version = version;
        Expanded = expanded;
        Expected = expected;
        Original = AlbumStorageService.ExportBackup(album, current.GetSaveData());
        Payload = AlbumStorageService.ExportBackup(album, data);

        var next = new CollectionService(album);
        next.LoadData(data);
        var a = current.GetStatistics();
        var b = next.GetStatistics();
        var metrics = new List<BackupMetric>();
        void Add(string label, object left, object right) =>
            metrics.Add(new(label, left.ToString()!, right.ToString()!));
        Add("Βασικά", a.Base.Total, b.Base.Total);
        Add("Αποκτημένα βασικά", a.Base.Owned, b.Base.Owned);
        Add("Βασικές ελλείψεις", a.Base.Missing, b.Base.Missing);
        Add("Ολοκλήρωση", $"{current.GetSummary().CompletionPercentage:0.#}%", $"{next.GetSummary().CompletionPercentage:0.#}%");
        Add("Μοναδικοί αποκτημένοι κωδικοί", a.All.Owned, b.All.Owned);
        Add("Συνολικά αντίτυπα", a.All.Copies, b.All.Copies);
        // Keep historical totals visible separately from exchangeable album copies.
        static int[] IncludingHistorical(CollectionService c) =>
            c.DuplicateStickers.Keys.Select(c.AvailableDuplicates).Where(n => n > 0).ToArray();
        var left = IncludingHistorical(current);
        var right = IncludingHistorical(next);
        bool outside = left.Sum() != current.GetTotalDuplicates() || right.Sum() != next.GetTotalDuplicates();
        Add(outside ? "Διπλά μαζί με εκτός λίστας" : "Διαθέσιμα διπλά", left.Sum(), right.Sum());
        Add(outside ? "Κωδικοί με διπλά μαζί με εκτός λίστας" : "Κωδικοί με διπλά", left.Length, right.Length);
        Add("Μη αναγνωρισμένοι", current.IgnoredCodes.Count, next.IgnoredCodes.Count);
        if (album.HasExtras)
        {
            Add("Αποκτημένα Extra", a.Extras.Owned, b.Extras.Owned);
            Add("Ελλείψεις Extra", a.Extras.Missing, b.Extras.Missing);
            foreach (var category in new[] { StickerEdition.Rare, StickerEdition.SuperRare })
                Add(category, current.GetCategorySummary(category).Owned, next.GetCategorySummary(category).Owned);
        }
        Available = new("Διαθέσιμα διπλά", current.GetTotalDuplicates().ToString(), next.GetTotalDuplicates().ToString());
        if (outside) metrics.Add(Available);
        Metrics = metrics.AsReadOnly();

        var warnings = new List<BackupWarning>();
        void Warn(string title, IEnumerable<string> changes)
        {
            var details = changes.ToArray();
            if (details.Length > 0) warnings.Add(new(title, details));
        }
        var existing = current.OwnedStickers.Union(current.DuplicateStickers.Keys).ToArray();
        Warn("Αποκτημένοι κωδικοί που θα αφαιρεθούν", current.OwnedStickers.Except(next.OwnedStickers));
        Warn("Μείωση φυσικών αντιτύπων", existing.Where(c => current.GetQuantity(c) > next.GetQuantity(c))
            .Select(c => $"{c} · {current.GetQuantity(c)} → {next.GetQuantity(c)}"));
        Warn("Μείωση διαθέσιμων διπλών", existing.Where(c => current.AvailableDuplicates(c) > next.AvailableDuplicates(c))
            .Select(c => $"{c} · {current.AvailableDuplicates(c)} → {next.AvailableDuplicates(c)}"));
        Warn("Αλλαγές στη λίστα άλμπουμ", current.AllStickers.Except(next.AllStickers).Select(c => $"− {c}")
            .Concat(next.AllStickers.Except(current.AllStickers).Select(c => $"+ {c}")));
        Warn("Αλλαγές σελίδας ή κατηγορίας", current.AllStickers.Intersect(next.AllStickers)
            .Where(c => current.StickerPages.TryGetValue(c, out var oldPage) != next.StickerPages.TryGetValue(c, out var newPage) || oldPage != newPage
                || !Equals(current.Metadata.GetValueOrDefault(c), next.Metadata.GetValueOrDefault(c))));
        Warn("Μη αναγνωρισμένοι που θα αφαιρεθούν", current.IgnoredCodes.Except(next.IgnoredCodes));
        Warn("Διπλά χωρίς αποκτημένο ή εκτός λίστας · διατηρούνται", next.DuplicateStickers.Keys
            .Where(c => !next.OwnedStickers.Contains(c)));
        Warn("Βασικοί κωδικοί χωρίς σελίδα", b.Base.Codes.Except(next.StickerPages.Keys));
        Warn("Ιστορικοί μη αναγνωρισμένοι που υπάρχουν στη λίστα", next.IgnoredCodes.Intersect(next.AllStickers));
        Warnings = warnings.AsReadOnly();
    }
}
