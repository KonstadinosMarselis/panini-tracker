using Microsoft.JSInterop;
using System.Text.Json;

namespace PaniniTracker.Web.Services
{
    public class BrowserStorageService
    {
        private readonly IJSRuntime _js;

        public BrowserStorageService(IJSRuntime js)
        {
            _js = js;
        }

        public ValueTask<string?> ReadRawAsync(string key) =>
            _js.InvokeAsync<string?>("localStorage.getItem", key);

        public ValueTask<bool> TryWriteAsync(string key, string? expected, string json) =>
            _js.InvokeAsync<bool>("paniniTryWrite", key, expected, json);

        internal ValueTask<bool> RemoveIfCurrentAsync(string key, string expected) =>
            _js.InvokeAsync<bool>("paniniRemoveIfCurrent", key, expected);

        public async Task SaveAsync<T>(string key, T value)
        {
            var json = JsonSerializer.Serialize(value);

            await _js.InvokeVoidAsync(
                "localStorage.setItem",
                key,
                json);
        }

        public async Task<T?> LoadAsync<T>(string key)
        {
            var json = await _js.InvokeAsync<string?>(
                "localStorage.getItem",
                key);

            if (string.IsNullOrWhiteSpace(json))
                return default;

            return JsonSerializer.Deserialize<T>(json);
        }

        public async Task RemoveAsync(string key)
        {
            await _js.InvokeVoidAsync(
                "localStorage.removeItem",
                key);
        }
    }
}
