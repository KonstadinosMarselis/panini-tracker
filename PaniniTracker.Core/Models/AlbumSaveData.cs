namespace PaniniTracker.Core.Models;

public sealed record AlbumSaveData(string AlbumId, int SchemaVersion, SaveData Data)
{
    public const int CurrentVersion = 2;
}
