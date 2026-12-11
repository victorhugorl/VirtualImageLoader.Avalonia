using System;
using Avalonia;
using Avalonia.Media;

namespace VirtualImageLoader.Avalonia.Leases;

/// <summary>
/// Factory helpers for creating <see cref="IImageHandle"/> instances in custom loaders.
/// </summary>
public static class ImageHandle {
    /// <summary>
    /// Creates a handle that disposes <paramref name="image"/> when released.
    /// </summary>
    public static IImageHandle Owned(
        IImage image,
        PixelSize? pixelSize = null,
        long? estimatedBytes = null,
        string formatId = "custom") {
        ArgumentNullException.ThrowIfNull(image);
        var resolvedPixels = pixelSize ?? EstimatePixelSize(image);
        var bytes = estimatedBytes ?? EstimateBytes(resolvedPixels);
        return new SharedImageHandle(image, resolvedPixels, bytes, formatId, () => (image as IDisposable)?.Dispose());
    }

    /// <summary>
    /// Creates a handle that invokes a custom release callback once when disposed.
    /// </summary>
    public static IImageHandle Create(
        IImage image,
        Action onRelease,
        PixelSize? pixelSize = null,
        long? estimatedBytes = null,
        string formatId = "custom") {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(onRelease);
        var resolvedPixels = pixelSize ?? EstimatePixelSize(image);
        var bytes = estimatedBytes ?? EstimateBytes(resolvedPixels);
        return new SharedImageHandle(image, resolvedPixels, bytes, formatId, onRelease);
    }

    /// <summary>
    /// Creates a handle that does not dispose the underlying image when released.
    /// </summary>
    public static IImageHandle NonOwning(
        IImage image,
        PixelSize? pixelSize = null,
        long? estimatedBytes = null,
        string formatId = "custom") {
        return Create(image, static () => { }, pixelSize, estimatedBytes, formatId);
    }

    internal static PixelSize EstimatePixelSize(IImage image) {
        var size = image.Size;
        var w = Math.Max(0, (int)Math.Ceiling(size.Width));
        var h = Math.Max(0, (int)Math.Ceiling(size.Height));
        return new PixelSize(w, h);
    }

    internal static long EstimateBytes(PixelSize pixelSize) {
        if (pixelSize.Width <= 0 || pixelSize.Height <= 0)
            return 1024;
        return (long)pixelSize.Width * pixelSize.Height * 4L;
    }
}
