namespace PaniniTracker.Core.Models;

// Classification depends on list metadata, not on the provisional S / SR prefixes.
public static class StickerEdition
{
    public const string Standard = "Toon Stars";
    public const string Rare = "Rare";
    public const string SuperRare = "Super-Rare";

    public static bool IsExtra(string? category) => category is Rare or SuperRare;
}
