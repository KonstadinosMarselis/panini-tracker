namespace PaniniTracker.Core.Services;

internal record StatisticsItem(string Code, string Group, string? Category, bool Extra,
    int Page, bool Owned, long Copies, int Duplicates);

public sealed class StatisticsRow
{
    internal StatisticsRow(string name, IEnumerable<StatisticsItem> items, string? displayName = null)
    {
        Name = name;
        DisplayName = displayName ?? name;
        foreach (var item in items)
        {
            Codes.Add(item.Code);
            if (item.Owned) Owned++;
            Copies += item.Copies;
            Duplicates += item.Duplicates;
        }
    }

    public string Name { get; }
    public string DisplayName { get; }
    public HashSet<string> Codes { get; } = new();
    public int Total => Codes.Count;
    public int Owned { get; }
    public int Missing => Total - Owned;
    public long Copies { get; }
    public int Duplicates { get; }
    public double Percent => Total == 0 ? 0 : 100d * Owned / Total;
}

public sealed class CollectionStatistics
{
    internal CollectionStatistics(PaniniTracker.Core.Models.AlbumDefinition album, IEnumerable<StatisticsItem> source)
    {
        var items = source.ToArray();
        var required = items.Where(x => !x.Extra).ToArray();
        All = new("Όλη η συλλογή", items);
        Base = new("Βασική συλλογή", required);
        Extras = new("Extra", items.Where(x => x.Extra));
        Teams = required.Where(x => x.Category == null && x.Group.Length > 0)
            .GroupBy(x => x.Group).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new StatisticsRow(g.Key, g, TeamNames.Display(album, g.Key))).ToArray();
        Pages = required.Where(x => x.Page > 0).GroupBy(x => x.Page).OrderBy(g => g.Key)
            .Select(g => new StatisticsRow($"Σελίδα {g.Key}", g)).ToArray();
        Categories = CategoriesOf(required);
        Optional = CategoriesOf(items.Where(x => x.Extra));
        var duplicates = items.Where(x => x.Duplicates > 0).ToArray();
        DuplicateCodes = duplicates.Length;
        TopCodes = duplicates.OrderByDescending(x => x.Duplicates)
            .ThenBy(x => CollectionService.NaturalSortKey(x.Code), StringComparer.Ordinal)
            .ThenBy(x => x.Code, StringComparer.Ordinal).Take(5)
            .Select(x => new StatisticsRow(x.Code, [x])).ToArray();
        var open = Teams.Where(x => x.Missing > 0);
        Closest = open.Where(x => x.Owned > 0).OrderBy(x => x.Missing).ThenByDescending(x => x.Percent).Take(5).ToArray();
        MostMissing = open.OrderByDescending(x => x.Missing).ThenBy(x => x.Percent).Take(5).ToArray();
    }

    public IEnumerable<StatisticsRow> FindTeams(string query)
    {
        var key = TeamNames.SearchKey(query);
        return Teams.Where(x => TeamNames.SearchKey(x.DisplayName).Contains(key, StringComparison.Ordinal))
            .OrderBy(x => TeamNames.SearchKey(x.DisplayName), StringComparer.Ordinal);
    }

    private static StatisticsRow[] CategoriesOf(IEnumerable<StatisticsItem> items) =>
        items.Where(x => x.Category != null).GroupBy(x => x.Category!)
            .Select(g => new StatisticsRow(g.Key, g)).ToArray();

    public StatisticsRow All { get; }
    public StatisticsRow Base { get; }
    public StatisticsRow Extras { get; }
    public StatisticsRow[] Teams { get; }
    public StatisticsRow[] Categories { get; }
    public StatisticsRow[] Optional { get; }
    public StatisticsRow[] Pages { get; }
    public StatisticsRow[] Closest { get; }
    public StatisticsRow[] MostMissing { get; }
    public StatisticsRow[] TopCodes { get; }
    public int DuplicateCodes { get; }
    public int CompletedTeams => Teams.Count(x => x.Missing == 0);
    public int CompletedPages => Pages.Count(x => x.Missing == 0);
    public double PagePercent => Pages.Length == 0 ? 0 : 100d * CompletedPages / Pages.Length;
    public long LooseCodes => All.Copies - All.Owned - All.Duplicates;
}
