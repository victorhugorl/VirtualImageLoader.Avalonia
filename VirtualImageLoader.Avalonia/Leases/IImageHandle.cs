using System;
using Avalonia;
using Avalonia.Media;

namespace VirtualImageLoader.Avalonia.Leases;

/// <summary>
/// Represents an owned consumer handle to a decoded image.
/// Disposing the handle releases this consumer's claim so underlying native resources can be reclaimed.
/// </summary>
public interface IImageHandle : IDisposable {
    /// <summary>
    /// Gets the decoded Avalonia image.
    /// </summary>
    IImage Image { get; }

    /// <summary>
    /// Gets the pixel dimensions of the decoded image.
    /// </summary>
    PixelSize PixelSize { get; }

    /// <summary>
    /// Gets the estimated unmanaged and managed byte footprint of this image.
    /// </summary>
    long EstimatedBytes { get; }

    /// <summary>
    /// Gets the identifier of the decoder that produced this image.
    /// </summary>
    string FormatId { get; }
}
