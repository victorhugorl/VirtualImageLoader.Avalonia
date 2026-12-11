namespace VirtualImageLoader.Avalonia.Sources;

/// <summary>
/// Scheduling priority for image fetch and decode operations.
/// </summary>
public enum ImageLoadPriority {
    /// <summary>
    /// Background prefetch for items not yet visible.
    /// </summary>
    Low = 0,

    /// <summary>
    /// Items inside the preload margin near the viewport.
    /// </summary>
    Normal = 1,

    /// <summary>
    /// Items currently visible inside the active viewport.
    /// </summary>
    High = 2
}
