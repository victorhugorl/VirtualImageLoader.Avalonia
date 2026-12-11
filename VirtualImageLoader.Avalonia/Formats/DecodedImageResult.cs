using System;
using Avalonia;
using Avalonia.Media;

namespace VirtualImageLoader.Avalonia.Formats;

/// <summary>
/// Represents the output of an <see cref="IImageFormatDecoder"/>.
/// </summary>
public sealed class DecodedImageResult : IDisposable {
    private int _disposed;

    public DecodedImageResult(
        IImage image,
        PixelSize pixelSize,
        long estimatedBytes,
        string formatId) {
        Image = image ?? throw new ArgumentNullException(nameof(image));
        PixelSize = pixelSize;
        EstimatedBytes = Math.Max(0, estimatedBytes);
        FormatId = string.IsNullOrWhiteSpace(formatId) ? "unknown" : formatId;
    }

    public IImage Image { get; }

    public PixelSize PixelSize { get; }

    public long EstimatedBytes { get; }

    public string FormatId { get; }

    public void Dispose() {
        if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        (Image as IDisposable)?.Dispose();
    }
}
