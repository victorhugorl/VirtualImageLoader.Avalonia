using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VirtualImageLoader.Avalonia.Sources;

/// <summary>
/// Resolves local filesystem paths and <c>file://</c> URIs.
/// </summary>
public sealed class LocalFileSourceProvider : ISourceProvider {
    public int Order => 100;

    public ValueTask<ImageSourceStream?> OpenAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();

        var candidate = request.Source;
        if (Uri.TryCreate(request.Source, UriKind.Absolute, out var uri)) {
            if (!uri.IsFile)
                return ValueTask.FromResult<ImageSourceStream?>(null);
            candidate = uri.LocalPath;
        }
        else if (candidate.Contains("://", StringComparison.Ordinal)) {
            return ValueTask.FromResult<ImageSourceStream?>(null);
        }

        if (!File.Exists(candidate))
            return ValueTask.FromResult<ImageSourceStream?>(null);

        var stream = new FileStream(
            candidate,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 16384,
            options: FileOptions.Asynchronous | FileOptions.SequentialScan);

        var ext = Path.GetExtension(candidate);
        return ValueTask.FromResult<ImageSourceStream?>(
            new ImageSourceStream(stream, fileExtension: string.IsNullOrEmpty(ext) ? null : ext));
    }
}
