using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VirtualImageLoader.Avalonia.Sources;

/// <summary>
/// Resolves inline RFC 2397 <c>data:</c> URIs (base64 or UTF-8 encoded, e.g. inline SVG/WebP/PNG).
/// </summary>
public sealed class DataUriSourceProvider : ISourceProvider {
    public int Order => 50;

    public ValueTask<ImageSourceStream?> OpenAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();

        if (!request.Source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return ValueTask.FromResult<ImageSourceStream?>(null);

        var commaIndex = request.Source.IndexOf(',');
        if (commaIndex < 5)
            return ValueTask.FromResult<ImageSourceStream?>(null);

        var header = request.Source.Substring(5, commaIndex - 5);
        var payload = request.Source.Substring(commaIndex + 1);

        var isBase64 = header.EndsWith(";base64", StringComparison.OrdinalIgnoreCase);
        var mediaType = isBase64
            ? header.Substring(0, header.Length - ";base64".Length)
            : header;

        var semiIdx = mediaType.IndexOf(';');
        if (semiIdx >= 0)
            mediaType = mediaType.Substring(0, semiIdx);

        mediaType = string.IsNullOrWhiteSpace(mediaType) ? null : mediaType.Trim();

        try {
            byte[] bytes = isBase64
                ? Convert.FromBase64String(payload)
                : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));

            return ValueTask.FromResult<ImageSourceStream?>(
                new ImageSourceStream(new MemoryStream(bytes, writable: false), contentType: mediaType));
        }
        catch {
            return ValueTask.FromResult<ImageSourceStream?>(null);
        }
    }
}
