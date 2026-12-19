using Microsoft.JSInterop;

namespace PaniniTracker.Web.Services;

public sealed class ThemeService(IJSRuntime js)
{
    internal const string Key = "panini_theme";
    public const string Default = "midnight";
    public static IReadOnlyList<string> Options { get; } =
        Array.AsReadOnly(new[] { Default, "light", "ocean", "emerald", "sunset", "royal", "graphite" });

    public string Current { get; private set; } = Default;
    public bool Saved { get; private set; } = true;

    private static string Validated(string? id) => id != null && Options.Contains(id) ? id : Default;

    public async Task<string?> StoredAsync()
    {
        var value = await js.InvokeAsync<string?>("localStorage.getItem", Key);
        return value != null && Options.Contains(value) ? value : null;
    }

    public async Task InitializeAsync() =>
        Current = Validated(await js.InvokeAsync<string?>("paniniTheme.current"));

    public async Task SelectAsync(string id)
    {
        Current = Validated(id);
        Saved = await js.InvokeAsync<bool>("paniniTheme.select", Current);
    }
}
