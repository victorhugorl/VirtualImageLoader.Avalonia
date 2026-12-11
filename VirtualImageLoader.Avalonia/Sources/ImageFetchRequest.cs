using System;
using Avalonia.Platform.Storage;

namespace VirtualImageLoader.Avalonia.Sources;

/// <summary>
/// Describes an image request including optional decode constraints for virtualization.
/// </summary>
public sealed record ImageFetchRequest {
    public ImageFetchRequest(
        string source,
        Uri? baseUri = null,
        IStorageProvider? storageProvider = null,
        int decodeWidth = 0,
        int decodeHeight = 0,
        ImageLoadPriority priority = ImageLoadPriority.Normal,
        string? formatHint = null) {
        if (string.IsNullOrWhiteSpace(source))
            throw new ArgumentException("Image source cannot be null or whitespace.", nameof(source));
        if (decodeWidth < 0)
            throw new ArgumentOutOfRangeException(nameof(decodeWidth));
        if (decodeHeight < 0)
            throw new ArgumentOutOfRangeException(nameof(decodeHeight));

        Source = source;
        BaseUri = baseUri;
        StorageProvider = storageProvider;
        DecodeWidth = decodeWidth;
        DecodeHeight = decodeHeight;
        Priority = priority;
        FormatHint = formatHint;
    }

    public string Source { get; }

    public Uri? BaseUri { get; }

    public IStorageProvider? StorageProvider { get; }

    /// <summary>
    /// Desired maximum decode pixel width, or 0 for unconstrained.
    /// </summary>
    public int DecodeWidth { get; }

    /// <summary>
    /// Desired maximum decode pixel height, or 0 for unconstrained.
    /// </summary>
    public int DecodeHeight { get; }

    public ImageLoadPriority Priority { get; }

    /// <summary>
    /// Optional explicit MIME type or extension hint (e.g. "image/webp", ".svg").
    /// </summary>
    public string? FormatHint { get; }
}
