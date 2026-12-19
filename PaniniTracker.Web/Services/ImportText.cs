using Microsoft.AspNetCore.Components.Forms;
using System.Text;

namespace PaniniTracker.Web.Services;

public static class ImportText
{
    public static async Task<string> ReadAsync(IBrowserFile file, int limit)
    {
        if (file.Size < 0 || file.Size > limit) throw new IOException();
        await using var stream = file.OpenReadStream(limit);
        return await DecodeAsync(stream, limit);
    }

    public static async Task<string> DecodeAsync(Stream stream, int limit)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[16384];
        while (true)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, limit - (int)bytes.Length + 1)));
            if (n == 0) break;
            if (bytes.Length + n > limit) throw new IOException();
            bytes.Write(buffer, 0, n);
        }

        // Match StreamReader's BOM support, with strict decoding for every encoding.
        var data = bytes.GetBuffer();
        var length = (int)bytes.Length;
        foreach (var encoding in Encodings)
        {
            var skip = encoding.Preamble.Length;
            if (!data.AsSpan(0, length).StartsWith(encoding.Preamble)) continue;
            try
            {
                var text = encoding.GetString(data, skip, length - skip);
                if (!text.Contains('\0') && !string.IsNullOrWhiteSpace(text)) return text;
            }
            catch (DecoderFallbackException) { }
            break;
        }
        throw new InvalidDataException("Το αρχείο δεν περιέχει έγκυρο κείμενο.");
    }

    private static readonly Encoding[] Encodings =
    [
        new UTF32Encoding(false, true, true), new UTF32Encoding(true, true, true),
        new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true),
        new UTF8Encoding(true, true), new UTF8Encoding(false, true)
    ];
}
