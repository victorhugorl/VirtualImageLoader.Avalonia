using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VirtualImageLoader.Avalonia.Sources;

/// <summary>
/// Resolves Avalonia <c>IStorageProvider</c> file and content URIs.
/// </summary>
public sealed class StorageFileSourceProvider : ISourceProvider {
    public int Order => 200;

    public async ValueTask<ImageSourceStream?> OpenAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();

        if (request.StorageProvider is null ||
            !Uri.TryCreate(request.Source, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeFile && uri.Scheme != "content")) {
            return null;
        }

        try {
            var file = await request.StorageProvider.TryGetFileFromPathAsync(uri).ConfigureAwait(false);
            if (file is null)
                return null;

            cancellationToken.ThrowIfCancellationRequested();
            var stream = await file.OpenReadAsync().ConfigureAwait(false);
            var ext = Path.GetExtension(file.Name);
            return new ImageSourceStream(
                stream,
                fileExtension: string.IsNullOrEmpty(ext) ? null : ext,
                extraOwner: file);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        }
        catch {
            return null;
        }
    }
}
