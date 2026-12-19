using System.Globalization;
using System.Text.RegularExpressions;
using PaniniTracker.Core.Models;

namespace PaniniTracker.Core.Services;

public static class AlbumListParser
{
    // Bound expansion before allocating rows, including repeated ranges.
    private const int MaxCodes = 100_000;
    private static readonly Regex Numbered = new(@"^([A-Z0-9]*?[A-Z])?([0-9]+)$",
        RegexOptions.NonBacktracking);

    private sealed class BatchBudget
    {
        private long remaining = 5 * 1024 * 1024;

        public void Reserve(long characters)
        {
            remaining -= characters;
            if (remaining < 0)
                throw new InvalidDataException("Η καταχώριση υπερβαίνει το όριο των 5.242.880 χαρακτήρων κωδικών.");
        }
    }

    // page | codes [ | group [ | category ] ]
    public static List<StickerDefinition> Parse(string text, AlbumDefinition album)
    {
        var budget = new BatchBudget();
        var rows = new List<StickerDefinition>();
        var seen = new HashSet<string>();
        using var reader = new StringReader(text);
        int line = 0;
        while (reader.ReadLine() is { } raw)
        {
            line++;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var fields = raw.Split('|', 5, StringSplitOptions.TrimEntries);
            if (fields.Length is < 2 or > 4) throw Invalid(line);
            int? page = null;
            if (int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                page = number;
            else if (fields[0] != "-") throw Invalid(line);

            var group = Label(fields.ElementAtOrDefault(2));
            var category = Label(fields.ElementAtOrDefault(3));
            // A dash denotes an unpaged optional edition, never a placeholder page.
            if ((page == null) != (album.HasExtras && StickerEdition.IsExtra(category)))
                throw Invalid(line);
            var before = rows.Count;
            var tokens = Tokens(fields[1].Replace('&', ' '));
            if (group == "ΟΛΑ") throw Invalid(line);
            foreach (var token in tokens)
            {
                var value = token;
                if (fields.Length == 2 && album.DefaultGroupSize is int size &&
                    Regex.IsMatch(token, "^[A-Z]+$"))
                {
                    if (size is < 1 or > MaxCodes) throw Invalid(line);
                    value = $"{token}1-{size}";
                }

                foreach (var code in Expand(budget, value, MaxCodes - rows.Count, line))
                {
                    if (!seen.Add(code)) throw Invalid(line);
                    rows.Add(new StickerDefinition
                    {
                        Page = page, Code = code, Group = group, Category = category
                    });
                }
            }
            if (rows.Count == before) throw Invalid(line);
        }
        if (rows.Count == 0) throw new InvalidDataException("Η λίστα είναι κενή.");
        return rows;
    }

    private static string? Label(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static IEnumerable<string> Tokens(string text)
    {
        text = text.ToUpperInvariant();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsWhiteSpace(text[i]) && text[i] is not (',' or ';')) continue;
            if (i > start) yield return text[start..i];
            start = i + 1;
        }
        if (start < text.Length) yield return text[start..];
    }

    internal static List<string> ParseInput(string text)
    {
        var budget = new BatchBudget();
        var result = new List<string>();
        foreach (var token in Tokens(text))
            result.AddRange(Expand(budget, token, MaxCodes - result.Count, 0));
        return result;
    }

    private static InvalidDataException Invalid(int line) => new(line == 0
        ? "Μη έγκυρο ή υπερβολικά μεγάλο εύρος κωδικών."
        : $"Μη έγκυρη λίστα ή επαναλαμβανόμενος κωδικός στη γραμμή {line}.");

    private static IEnumerable<string> Expand(BatchBudget budget, string token, int remaining, int line)
    {
        if (remaining <= 0) throw Invalid(line);
        var dash = token.IndexOf('-');
        if (dash < 0)
        {
            if (line > 0 && !Regex.IsMatch(token, "^[A-Z0-9]+$")) throw Invalid(line);
            budget.Reserve(token.Length);
            yield return token;
            yield break;
        }

        var left = Numbered.Match(token[..dash]);
        var right = Numbered.Match(token[(dash + 1)..]);
        var prefix = left.Groups[1].Value;
        if (!left.Success || !right.Success ||
            (right.Groups[1].Success && right.Groups[1].Value != prefix))
        {
            if (line > 0) throw Invalid(line);
            budget.Reserve(token.Length);
            yield return token;
            yield break;
        }

        var a = left.Groups[2].Value;
        var b = right.Groups[2].Value;
        if (!int.TryParse(a, out var start) || !int.TryParse(b, out var end) ||
            Math.Abs((long)end - start) >= remaining) throw Invalid(line);

        int width = Math.Max(Padding(a), Padding(b));
        if (width > 128) throw Invalid(line);
        // Count exact formatted lengths by decimal bands before materializing any code.
        long high = Math.Max(start, end);
        long low = Math.Min(start, end);
        long boundary = 10;
        for (int digits = 1; low <= high; digits++, boundary *= 10)
        {
            long last = Math.Min(high, boundary - 1);
            if (last < low) continue;
            budget.Reserve((last - low + 1) * (prefix.Length + (long)Math.Max(width, digits)));
            low = last + 1;
        }
        for (long i = Math.Min(start, end); i <= Math.Max(start, end); i++)
            yield return prefix + i.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
    }

    private static int Padding(string number) =>
        number.Length > 1 && number[0] == '0' ? number.Length : 0;
}
