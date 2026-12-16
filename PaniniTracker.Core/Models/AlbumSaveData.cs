namespace PaniniTracker.Core.Models;

public sealed record AlbumSaveData(string AlbumId, int SchemaVersion, SaveData Data)
{
    public const int BaseVersion = 2;
    public const int CurrentVersion = 3;
}
