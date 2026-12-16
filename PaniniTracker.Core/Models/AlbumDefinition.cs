namespace PaniniTracker.Core.Models;

public sealed record AlbumDefinition(string Id, string Name)
{
    public static AlbumDefinition Fifa { get; } = new("fifa-world-cup-2026", "FIFA World Cup 2026");
}
