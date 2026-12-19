using Microsoft.JSInterop;
using PaniniTracker.Core.Models;

namespace PaniniTracker.Web.Services;

internal static class UnknownExport
{
    internal static ValueTask Download(IJSRuntime js, AlbumDefinition album, string text)
    {
        var id = new string(album.Id.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Take(80).ToArray());
        return js.InvokeVoidAsync("downloadFile", $"panini_{id}_unrecognized_{DateTime.Now:yyyy-MM-dd}.txt",
            text, "text/plain;charset=utf-8");
    }
}
