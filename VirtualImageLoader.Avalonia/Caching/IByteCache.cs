using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VirtualImageLoader.Avalonia.Caching;

/// <summary>
/// Persistent byte cache for encoded network image payloads.
/// </summary>
public interface IByteCache {
    /// <summary>
    /// Opens a readable, seekable stream for a cached key, or returns <see langword="null"/> on miss.
    /// </summary>
    ValueTask<Stream?> TryOpenReadAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists <paramref name="source"/> to the cache and returns a readable, seekable stream to the stored entry.
    /// </summary>
    Task<Stream> StoreAndOpenReadAsync(
        string key,
        Stream source,
        CancellationToken cancellationToken = default);

    Task RemoveAsync(string key, CancellationToken cancellationToken = default);

    void Clear();
}
