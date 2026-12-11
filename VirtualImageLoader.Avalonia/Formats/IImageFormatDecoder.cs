using System.Threading.Tasks;

namespace VirtualImageLoader.Avalonia.Formats;

/// <summary>
/// Extensible contract for decoding specific image formats (PNG, JPEG, WebP, SVG, AVIF, etc.).
/// </summary>
public interface IImageFormatDecoder {
    /// <summary>
    /// Unique decoder identifier (e.g. "raster", "svg", "webp").
    /// </summary>
    string FormatId { get; }

    /// <summary>
    /// Selection priority (descending). Higher priority decoders are checked before generic fallbacks.
    /// </summary>
    int Priority { get; }

    /// <summary>
    /// Returns <see langword="true"/> if this decoder handles the probed payload.
    /// </summary>
    bool CanDecode(ImageFormatProbe probe);

    /// <summary>
    /// Decodes the image stream into an Avalonia image and byte-size estimate.
    /// </summary>
    Task<DecodedImageResult> DecodeAsync(ImageDecodeContext context);
}
