namespace PaniniTracker.Core.Models;

public sealed record AlbumDefinition(string Id, string Name,
    int? DefaultGroupSize = null, bool InferGroupFromPrefix = false)
{
    public static AlbumDefinition Fifa { get; } = new("fifa-world-cup-2026", "FIFA World Cup 2026",
        DefaultGroupSize: 20, InferGroupFromPrefix: true);
}
