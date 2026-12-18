using System.Globalization;
using System.Text;
using PaniniTracker.Core.Models;

namespace PaniniTracker.Core.Services;

public static class TeamNames
{
    private static readonly Dictionary<string, string> Countries = new()
    {
        ["ALG"] = "Αλγερία",
        ["ARG"] = "Αργεντινή",
        ["AUS"] = "Αυστραλία",
        ["AUT"] = "Αυστρία",
        ["BEL"] = "Βέλγιο",
        ["BIH"] = "Βοσνία και Ερζεγοβίνη",
        ["BRA"] = "Βραζιλία",
        ["CAN"] = "Καναδάς",
        ["CIV"] = "Ακτή Ελεφαντοστού",
        ["COD"] = "Λαϊκή Δημοκρατία του Κονγκό",
        ["COL"] = "Κολομβία",
        ["CPV"] = "Πράσινο Ακρωτήριο",
        ["CRO"] = "Κροατία",
        ["CUW"] = "Κουρασάο",
        ["CZE"] = "Τσεχία",
        ["ECU"] = "Ισημερινός",
        ["EGY"] = "Αίγυπτος",
        ["ENG"] = "Αγγλία",
        ["ESP"] = "Ισπανία",
        ["FRA"] = "Γαλλία",
        ["GER"] = "Γερμανία",
        ["GHA"] = "Γκάνα",
        ["HAI"] = "Αϊτή",
        ["IRN"] = "Ιράν",
        ["IRQ"] = "Ιράκ",
        ["JOR"] = "Ιορδανία",
        ["JPN"] = "Ιαπωνία",
        ["KOR"] = "Νότια Κορέα",
        ["KSA"] = "Σαουδική Αραβία",
        ["MAR"] = "Μαρόκο",
        ["MEX"] = "Μεξικό",
        ["NED"] = "Ολλανδία",
        ["NOR"] = "Νορβηγία",
        ["NZL"] = "Νέα Ζηλανδία",
        ["PAN"] = "Παναμάς",
        ["PAR"] = "Παραγουάη",
        ["POR"] = "Πορτογαλία",
        ["QAT"] = "Κατάρ",
        ["RSA"] = "Νότια Αφρική",
        ["SCO"] = "Σκωτία",
        ["SEN"] = "Σενεγάλη",
        ["SUI"] = "Ελβετία",
        ["SWE"] = "Σουηδία",
        ["TUN"] = "Τυνησία",
        ["TUR"] = "Τουρκία",
        ["URU"] = "Ουρουγουάη",
        ["USA"] = "Ηνωμένες Πολιτείες Αμερικής",
        ["UZB"] = "Ουζμπεκιστάν",
    };

    public static string Display(AlbumDefinition album, string code) =>
        album.Id == AlbumDefinition.Fifa.Id && Countries.TryGetValue(code, out var country)
            ? $"{country} · {code}" : code;

    public static string SearchKey(string text) =>
        new string(text.Trim().Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .ToArray()).ToUpperInvariant();
}
