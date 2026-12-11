using System;

namespace VirtualImageLoader.Avalonia.Caching;

/// <summary>
/// Configuration options for <see cref="MemoryImageStore"/>.
/// Defaults enforce bounded memory usage so decoded bitmaps cannot grow unboundedly in RAM.
/// </summary>
public sealed class MemoryCacheOptions {
    /// <summary>
    /// Maximum decoded byte budget retained in strong cache (default 64 MB). Set to <see langword="null"/> to disable byte cap.
    /// </summary>
    public long? MaxMemoryBytes { get; init; } = 64L * 1024 * 1024;

    /// <summary>
    /// Maximum number of entries retained in strong cache (default 256). Set to <see langword="null"/> to disable entry cap.
    /// </summary>
    public int? MaxEntries { get; init; } = 256;

    /// <summary>
    /// Sliding idle expiration after last access (default 5 minutes).
    /// </summary>
    public TimeSpan? SlidingExpiration { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Maximum absolute lifetime in cache regardless of access.
    /// </summary>
    public TimeSpan? AbsoluteExpiration { get; init; }

    public void Validate() {
        if (MaxMemoryBytes is <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxMemoryBytes));
        if (MaxEntries is <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxEntries));
        if (SlidingExpiration is { } sliding && sliding <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(SlidingExpiration));
        if (AbsoluteExpiration is { } absolute && absolute <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(AbsoluteExpiration));
    }
}
