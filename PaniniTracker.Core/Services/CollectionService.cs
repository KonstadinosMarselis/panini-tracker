using PaniniTracker.Core.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace PaniniTracker.Core.Services
{
    public class CollectionService
    {
        private readonly AlbumDefinition album;
        public AlbumDefinition Album => album;
        private Dictionary<string, StickerMetadata> metadata = new();
        public IReadOnlyDictionary<string, StickerMetadata> Metadata => metadata;

        public CollectionService() : this(AlbumDefinition.Fifa) { }

        public CollectionService(AlbumDefinition album) => this.album = album;

        public HashSet<string> AllStickers { get; private set; } = new();

        public HashSet<string> OwnedStickers { get; private set; } = new();

        public HashSet<string> IgnoredCodes { get; private set; } = new();

        public Dictionary<string, int> StickerPages { get; private set; } = new();
        public Dictionary<string, int> DuplicateStickers { get; private set; } = new();
        public void LoadData(SaveData data)
        {
            AllStickers = data.All.ToHashSet();
            OwnedStickers = data.Owned.ToHashSet();
            IgnoredCodes = data.Ignored.ToHashSet();
            StickerPages = new(data.Pages);
            DuplicateStickers = data.Duplicates == null ? new() : new(data.Duplicates);
            metadata = data.Metadata == null ? new() : new(data.Metadata);
        }
        public SaveData GetSaveData()
        {
            return new SaveData
            {
                All = AllStickers.ToList(),
                Owned = OwnedStickers.ToList(),
                Ignored = IgnoredCodes.ToList(),
                Pages = new(StickerPages),
                Duplicates = new(DuplicateStickers),
                Metadata = metadata.Count == 0 ? null : new(metadata)
            };
        }
        public void ImportAlbumList(string text)
        {
            var stickers = AlbumListParser.Parse(text, album);
            var codes = stickers.Select(s => s.Code).ToHashSet();
            if (!OwnedStickers.IsSubsetOf(codes))
                throw new InvalidDataException("Η νέα λίστα δεν περιλαμβάνει όλα τα αποκτημένα αυτοκόλλητα. Η συλλογή διατηρήθηκε.");

            var pages = stickers.Where(s => s.Page.HasValue).ToDictionary(s => s.Code, s => s.Page!.Value);
            var labels = stickers.Where(s => s.Group != null || s.Category != null)
                .ToDictionary(s => s.Code, s => new StickerMetadata(s.Group, s.Category));
            AllStickers = codes;
            StickerPages = pages;
            metadata = labels;
        }

        public void ImportDuplicates(string text)
        {
            foreach (var code in ParseDuplicateCodes(text))
                DuplicateStickers[code] = DuplicateStickers.GetValueOrDefault(code) + 1;
        }
        public AddStickerResult AddOwnedCodes(string text)
        {
            return AddOwnedCodes(ParseCodes(text));
        }
        public AddStickerResult AddOwnedCodes(List<string> codes)
        {
            var result = new AddStickerResult();

            foreach (var code in codes)
            {
                if (AllStickers.Count > 0 && !AllStickers.Contains(code))
                {
                    IgnoredCodes.Add(code);
                    result.Unknown++;
                    continue;
                }

                if (OwnedStickers.Contains(code))
                {
                    if (!DuplicateStickers.ContainsKey(code))
                        DuplicateStickers[code] = 0;

                    DuplicateStickers[code]++;

                    result.Duplicates++;
                    continue;
                }

                OwnedStickers.Add(code);
                result.Added++;
            }

            return result;
        }
        public int RemoveOwnedCodes(string text)
        {
            return RemoveOwnedCodes(ParseCodes(text));
        }

        public int RemoveOwnedCodes(List<string> codes)
        {
            int removed = 0;

            foreach (var code in codes)
            {
                if (OwnedStickers.Remove(code))
                    removed++;
            }

            return removed;
        }
        public bool RemoveOwnedCode(string code)
        {
            return OwnedStickers.Remove(code.ToUpperInvariant().Trim());
        }
        public List<DuplicateStickerRow> GetDuplicateRows(string search, string group, string sortMode, string? category = null)
        {
            return DuplicateStickers
                .Where(x => x.Value > 0)
                .Where(x => MatchFilter(x.Key, search, group, category))
                .Select(x => new DuplicateStickerRow
                {
                    Code = x.Key,
                    Count = x.Value,
                    Page = StickerPages.TryGetValue(x.Key, out var page) ? page : null
                })
                .OrderBy(x => sortMode == "Σελίδα" ? x.Page ?? int.MaxValue : 0)
                .ThenBy(x => album.HasExtras ? NaturalSortKey(x.Code) : x.Code)
                .ToList();
        }

        public long GetQuantity(string code) =>
            (OwnedStickers.Contains(code) ? 1L : 0L) + DuplicateStickers.GetValueOrDefault(code);

        // Reserve one physical copy even if a legacy record has no Owned flag.
        public int AvailableDuplicates(string code) => (int)Math.Max(0, GetQuantity(code) - 1);

        public bool ChangeDuplicateQuantity(string code, int step) =>
            AvailableDuplicates(code) > 0 && ChangeQuantity(code, step);

        public bool ChangeQuantity(string code, int step)
        {
            if (step is not (1 or -1) || !AllStickers.Contains(code)) return false;
            // Bulk removal and legacy imports can leave duplicates without an owned copy.
            // Count those copies once and normalize only the edited sticker.
            var next = GetQuantity(code) + step;
            if (next < 0) return false;
            var duplicates = Math.Max(0, next - 1);
            if (duplicates - DuplicateStickers.GetValueOrDefault(code) + GetTotalDuplicates() > int.MaxValue)
                return false;

            if (next == 0) OwnedStickers.Remove(code);
            else OwnedStickers.Add(code);
            if (duplicates == 0) DuplicateStickers.Remove(code);
            else DuplicateStickers[code] = (int)duplicates;
            return true;
        }

        public List<StickerRow> GetAllRows(string search, string group, string sortMode, string? category = null) =>
            SortCodes(AllStickers.Where(code => MatchFilter(code, search, group, category)), sortMode)
                .Select(ToStickerRow).ToList();

        public int GetTotalDuplicates()
        {
            return DuplicateStickers.Values.Sum();
        }
        public List<StickerRow> GetMissingRows(string search, string group, string sortMode, string? category = null, bool extras = false)
        {
            return SortCodes(
                    MissingCodes(extras)
                        .Where(code => MatchFilter(code, search, group, category)),
                    sortMode)
                .Select(ToStickerRow)
                .ToList();
        }
        public List<StickerRow> GetOwnedRows(string search, string group, string sortMode, string? category = null)
        {
            return SortCodes(
                    OwnedStickers.Where(code => MatchFilter(code, search, group, category)),
                    sortMode)
                .Select(ToStickerRow)
                .ToList();
        }
        public List<StickerRow> GetIgnoredRows(string search, string group, string sortMode, string? category = null)
        {
            return SortCodes(
                    IgnoredCodes.Where(code => MatchFilter(code, search, group, category)),
                    sortMode)
                .Select(ToStickerRow)
                .ToList();
        }
        // Legacy FIFA saves have no metadata. Resolve the category without rewriting them.
        private bool IsCocaCola(string code) =>
            album.Id == AlbumDefinition.Fifa.Id && AlbumDefinition.IsCocaColaCode(code);

        public string? CategoryOf(string code) => metadata.GetValueOrDefault(code)?.Category
            ?? (IsCocaCola(code) ? AlbumDefinition.CocaCola : null);

        private bool IsExtra(string code) => album.HasExtras && StickerEdition.IsExtra(CategoryOf(code));

        private IEnumerable<string> MissingCodes(bool extras) =>
            AllStickers.Where(code => IsExtra(code) == extras && !OwnedStickers.Contains(code));

        public CollectionSummary GetSummary() => album.HasExtras
            ? Summarize(AllStickers.Where(code => !IsExtra(code)))
            : Summary(AllStickers.Count, OwnedStickers.Count);

        public CollectionSummary GetCategorySummary(string category) =>
            Summarize(AllStickers.Where(code => CategoryOf(code) == category));

        public CollectionSummary GetExtraSummary() => Summarize(AllStickers.Where(IsExtra));
        public CollectionSummary GetCollectorSummary() => Summarize(AllStickers);

        private CollectionSummary Summarize(IEnumerable<string> codes)
        {
            int total = 0, owned = 0;
            foreach (var code in codes)
            {
                total++;
                if (OwnedStickers.Contains(code)) owned++;
            }
            return Summary(total, owned);
        }

        private static CollectionSummary Summary(int total, int owned)
        {
            int missing = total - owned;

            return new CollectionSummary
            {
                Total = total,
                Owned = owned,
                Missing = missing,
                CompletionPercentage = total == 0
                    ? 0
                    : Math.Round(owned * 100.0 / total, 1)
            };
        }
        public List<GroupStatsRow> GetGroupStats()
        {
            return AllStickers
                .GroupBy(GetGroup)
                .Where(g => !string.IsNullOrWhiteSpace(g.Key))
                .Select(g =>
                {
                    var total = g.Count();
                    var owned = g.Count(code => OwnedStickers.Contains(code));
                    var missing = total - owned;

                    return new GroupStatsRow
                    {
                        Group = g.Key,
                        Owned = owned,
                        Total = total,
                        Missing = missing,
                        CompletionPercentage = total == 0
                            ? 0
                            : Math.Round(owned * 100.0 / total, 1)
                    };
                })
                .OrderByDescending(x => x.CompletionPercentage)
                .ThenBy(x => x.Missing)
                .ToList();
        }
        public List<GroupStatsRow> GetTop5ClosestGroups()
        {
            return GetGroupStats()
                .Where(x => x.Missing > 0)
                .OrderBy(x => x.Missing)
                .ThenByDescending(x => x.CompletionPercentage)
                .Take(5)
                .ToList();
        }
        public List<string> GetGroups()
        {
            var groups = AllStickers
                .Select(GetGroup)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct()
                .OrderBy(x => x)
                .ToList();

            groups.Insert(0, "ΟΛΑ");

            return groups;
        }
        // A legacy copy without an Owned flag still belongs to the collection.
        private IEnumerable<string> ExportableMissing(bool extras) =>
            MissingCodes(extras).Where(code => GetQuantity(code) == 0);

        public bool HasExportableMissing(bool extras) => ExportableMissing(extras).Any();

        public string ExportMissingText(bool extras = false)
        {
            var lines = SortCodes(ExportableMissing(extras), "Σελίδα")
                .Select(code =>
                {
                    var page = StickerPages.TryGetValue(code, out var p)
                        ? $"{p} | "
                        : "";

                    return $"{page}{code}";
                });

            return string.Join(Environment.NewLine, lines);
        }
        public static List<string> ParseCodes(string text) =>
            AlbumListParser.ParseInput(text).Distinct().ToList();

        public static List<string> ParseDuplicateCodes(string text) =>
            AlbumListParser.ParseInput(text);

        public static List<StickerDefinition> ParseAlbumList(string text) =>
            AlbumListParser.Parse(text, AlbumDefinition.Fifa);

        private bool MatchFilter(string code, string search, string group, string? category)
        {
            if (!string.IsNullOrEmpty(category) && CategoryOf(code) != category) return false;
            search = search.Trim().ToUpperInvariant();

            if (!string.IsNullOrWhiteSpace(search) && !code.Contains(search))
                return false;

            if (group != "ΟΛΑ" && GetGroup(code) != group)
                return false;

            return true;
        }
        private StickerRow ToStickerRow(string code)
        {
            return new StickerRow
            {
                Code = code,
                Page = StickerPages.TryGetValue(code, out var page) ? page : null
            };
        }
        private IEnumerable<string> SortCodes(IEnumerable<string> codes, string sortMode)
        {
            if (sortMode == "Σελίδα")
            {
                return codes
                    .OrderBy(code => StickerPages.TryGetValue(code, out var page) ? page : int.MaxValue)
                    .ThenBy(NaturalSortKey);
            }

            return codes.OrderBy(NaturalSortKey);
        }
        public CollectionStatistics GetStatistics() => new(album, AllStickers.Select(code =>
        {
            var group = GetGroup(code);
            var category = CategoryOf(code);
            if (album.Id == AlbumDefinition.Fifa.Id && group == "FWC") category ??= group;
            return new StatisticsItem(code, group, category, IsExtra(code),
                StickerPages.GetValueOrDefault(code), OwnedStickers.Contains(code),
                GetQuantity(code), AvailableDuplicates(code));
        }));

        internal string GetGroup(string code)
        {
            if (metadata.TryGetValue(code, out var label) && label.Group != null)
                return label.Group;
            if (IsCocaCola(code)) return AlbumDefinition.CocaCola;
            if (!album.InferGroupFromPrefix) return "";
            var match = Regex.Match(code, @"^[A-Z]+");
            return match.Success ? match.Value : "";
        }
        public static string NaturalSortKey(string code)
        {
            return Regex.Replace(code, @"\d+", m => m.Value.PadLeft(6, '0'));
        }
    }
}
