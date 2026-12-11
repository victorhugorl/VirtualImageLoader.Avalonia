using System;
using System.Threading;
using System.Threading.Tasks;
using VirtualImageLoader.Avalonia.Formats;
using VirtualImageLoader.Avalonia.Leases;

namespace VirtualImageLoader.Avalonia.Caching;

/// <summary>
/// Manages shared decoded images, deduplicates concurrent loads, and issues consumer handles.
/// </summary>
public interface IImageMemoryStore : IDisposable {
    long CurrentMemoryBytes { get; }

    int Count { get; }

    Task<IImageHandle?> GetOrLoadAsync(
        ImageCacheKey key,
        Func<CancellationToken, Task<DecodedImageResult?>> factory,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Evicts up to the specified fraction [0..1] of cached strong entries (least-recently-used first).
    /// </summary>
    void TrimMemory(double ratio = 1.0);

    void Clear();
}
