namespace PaniniTracker.Core.Models;

public sealed record AlbumDefinition(string Id, string Name,
    int? DefaultGroupSize = null, bool InferGroupFromPrefix = false,
    string Season = "", string Sport = "", string? CoverPath = null,
    bool IsAvailable = true, string? ListResource = null,
    string InputExample = "", string ListExample = "", string DuplicateExample = "",
    bool HasExtras = false, string CoverTheme = "field")
{
    public static AlbumDefinition EuroLeague { get; } = new("euroleague-2026-2027", "Panini EuroLeague 2026–2027",
        Season: "2026–2027", Sport: "Μπάσκετ", CoverPath: "images/albums/euroleague-2026-2027.png",
        ListResource: "EuroLeague2026.txt", HasExtras: true, CoverTheme: "court",
        InputExample: "1, 25, 271-288, 468, 243, S243, SR243",
        ListExample: "32 | 271-276 | Olympiacos Piraeus",
        DuplicateExample: "243 243 S243 SR243 SR243");

    public const string CocaCola = "Coca-Cola";
    private static readonly HashSet<string> CocaColaCodes =
        Enumerable.Range(1, 12).Select(i => $"COC{i}").ToHashSet();

    public static bool IsCocaColaCode(string code) => CocaColaCodes.Contains(code);

    public static AlbumDefinition Fifa { get; } = new("fifa-world-cup-2026", "Panini FIFA World Cup 2026",
        DefaultGroupSize: 20, InferGroupFromPrefix: true,
        Season: "2026", Sport: "Ποδόσφαιρο", ListResource: "Fifa2026.txt",
        CoverPath: "images/albums/fifa-world-cup-2026.png",
        InputExample: "ARG1 ARG2 FWC5 ή ARG1-ARG20",
        ListExample: "3 | FWC1-FWC3, 8 | MEX, 12 | ARG",
        DuplicateExample: "ARG2 ARG2 ARG2 MEX5 MEX5");
}
