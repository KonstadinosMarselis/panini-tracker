namespace PaniniTracker.Core.Models;

public sealed record AlbumDefinition(string Id, string Name,
    int? DefaultGroupSize = null, bool InferGroupFromPrefix = false,
    string Season = "", string Sport = "", string? CoverPath = null,
    bool IsAvailable = true, string? ListResource = null,
    string InputExample = "", string ListExample = "", string DuplicateExample = "")
{
    public static AlbumDefinition Fifa { get; } = new("fifa-world-cup-2026", "Panini FIFA World Cup 2026",
        DefaultGroupSize: 20, InferGroupFromPrefix: true,
        Season: "2026", Sport: "Ποδόσφαιρο", ListResource: "Fifa2026.txt",
        CoverPath: "images/albums/fifa-world-cup-2026.png",
        InputExample: "ARG1 ARG2 FWC5 ή ARG1-ARG20",
        ListExample: "3 | FWC1-FWC3, 8 | MEX, 12 | ARG",
        DuplicateExample: "ARG2 ARG2 ARG2 MEX5 MEX5");
}
