using System;
using System.IO;
using System.Threading;

namespace VirtualImageLoader.Avalonia.Formats;

/// <summary>
/// Context passed to an <see cref="IImageFormatDecoder"/> during decoding.
/// </summary>
public sealed class ImageDecodeContext {
    public ImageDecodeContext(
        Stream stream,
        ImageFormatProbe probe,
        int targetWidth = 0,
        int targetHeight = 0,
        CancellationToken cancellationToken = default) {
        Stream = stream ?? throw new ArgumentNullException(nameof(stream));
        Probe = probe ?? throw new ArgumentNullException(nameof(probe));
        TargetWidth = targetWidth;
        TargetHeight = targetHeight;
        CancellationToken = cancellationToken;
    }

    /// <summary>
    /// Seekable stream positioned at the beginning of the encoded image payload.
    /// </summary>
    public Stream Stream { get; }

    public ImageFormatProbe Probe { get; }

    /// <summary>
    /// Target maximum pixel width, or 0 for native width.
    /// </summary>
    public int TargetWidth { get; }

    /// <summary>
    /// Target maximum pixel height, or 0 for native height.
    /// </summary>
    public int TargetHeight { get; }

    public CancellationToken CancellationToken { get; }
}
