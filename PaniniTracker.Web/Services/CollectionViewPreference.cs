using Microsoft.JSInterop;

namespace PaniniTracker.Web.Services;

public sealed class CollectionViewPreference(IJSRuntime js)
{
    public const string Key = "panini_collection_view";

    public async Task<bool> IsGridAsync()
    {
        try { return await js.InvokeAsync<string?>("localStorage.getItem", Key) == "grid"; }
        catch (JSException) { return false; }
    }

    public ValueTask SaveAsync(bool grid) =>
        js.InvokeVoidAsync("localStorage.setItem", Key, grid ? "grid" : "list");
}
