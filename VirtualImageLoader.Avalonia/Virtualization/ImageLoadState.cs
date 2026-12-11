namespace VirtualImageLoader.Avalonia.Virtualization;

/// <summary>
/// Lifecycle state of a virtualized image control.
/// </summary>
public enum ImageLoadState {
    Unloaded = 0,
    DeferredOffscreen = 1,
    Loading = 2,
    Loaded = 3,
    Failed = 4,
    Canceled = 5
}
