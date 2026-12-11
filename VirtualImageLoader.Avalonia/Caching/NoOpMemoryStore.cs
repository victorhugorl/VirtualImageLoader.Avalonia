using System;
using System.Threading;
using System.Threading.Tasks;
using VirtualImageLoader.Avalonia.Formats;
using VirtualImageLoader.Avalonia.Leases;

namespace VirtualImageLoader.Avalonia.Caching;

/// <summary>
/// Transient store that never retains decoded images across requests.
/// </summary>
public sealed class NoOpMemoryStore : IImageMemoryStore {
    private bool _disposed;

    public long CurrentMemoryBytes => 0;

    public int Count => 0;

    public async Task<IImageHandle?> GetOrLoadAsync(
        ImageCacheKey key,
        Func<CancellationToken, Task<DecodedImageResult?>> factory,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(factory);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var decoded = await factory(cancellationToken).ConfigureAwait(false);
        if (decoded is null)
            return null;

        return ImageHandle.Owned(decoded.Image, decoded.PixelSize, decoded.EstimatedBytes, decoded.FormatId);
    }

    public void TrimMemory(double ratio = 1.0) {
    }

    public void Clear() {
    }

    public void Dispose() {
        _disposed = true;
    }
}
