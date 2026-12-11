using System;

namespace VirtualImageLoader.Avalonia.Caching;

/// <summary>
/// Composite cache key separating variants by source, base URI, and target decode bounds.
/// </summary>
public readonly record struct ImageCacheKey(
    string Source,
    string? BaseUri,
    int DecodeWidth,
    int DecodeHeight) {
    public string ToDiskKey() {
        return string.IsNullOrEmpty(BaseUri) ? Source : $"{BaseUri}|{Source}";
    }
}
