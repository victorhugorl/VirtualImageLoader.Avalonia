using System;

namespace VirtualImageLoader.Avalonia.Caching;

/// <summary>
/// Options controlling persistent disk byte caching.
/// </summary>
public sealed class DiskByteCacheOptions {
    public string Directory { get; init; } = PathHelper.DefaultCacheDirectory;

    /// <summary>
    /// Maximum total bytes retained on disk (default 256 MB). Null disables size pruning.
    /// </summary>
    public long? MaxDiskBytes { get; init; } = 256L * 1024 * 1024;

    /// <summary>
    /// Maximum age of cached disk entries before expiration (default 7 days). Null disables age expiration.
    /// </summary>
    public TimeSpan? MaxAge { get; init; } = TimeSpan.FromDays(7);

    public void Validate() {
        if (string.IsNullOrWhiteSpace(Directory))
            throw new ArgumentException("Cache directory cannot be empty.", nameof(Directory));
        if (MaxDiskBytes is <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxDiskBytes));
        if (MaxAge is { } age && age <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(MaxAge));
    }

    private static class PathHelper {
        public static string DefaultCacheDirectory =>
            System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VirtualImageLoader",
                "Cache");
    }
}
