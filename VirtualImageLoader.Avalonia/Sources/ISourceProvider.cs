using System.Threading;
using System.Threading.Tasks;

namespace VirtualImageLoader.Avalonia.Sources;

/// <summary>
/// Resolves an <see cref="ImageFetchRequest"/> into an encoded byte stream.
/// </summary>
public interface ISourceProvider {
    /// <summary>
    /// Execution order (ascending). Lower values run earlier.
    /// </summary>
    int Order { get; }

    ValueTask<ImageSourceStream?> OpenAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken = default);
}
