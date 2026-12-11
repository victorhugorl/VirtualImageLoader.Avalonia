using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform;

namespace VirtualImageLoader.Avalonia.Sources;

/// <summary>
/// Resolves Avalonia embedded assets (<c>avares:</c>, <c>resm:</c>, and relative asset paths).
/// </summary>
public sealed class AvaloniaAssetSourceProvider : ISourceProvider {
    public int Order => 300;

    public ValueTask<ImageSourceStream?> OpenAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Uri.TryCreate(request.Source, UriKind.RelativeOrAbsolute, out var uri))
            return ValueTask.FromResult<ImageSourceStream?>(null);

        if (uri.IsAbsoluteUri &&
            (uri.Scheme == Uri.UriSchemeHttp ||
             uri.Scheme == Uri.UriSchemeHttps ||
             uri.Scheme == "data")) {
            return ValueTask.FromResult<ImageSourceStream?>(null);
        }

        try {
            if (!AssetLoader.Exists(uri, request.BaseUri))
                return ValueTask.FromResult<ImageSourceStream?>(null);

            cancellationToken.ThrowIfCancellationRequested();
            var stream = AssetLoader.Open(uri, request.BaseUri);
            var path = uri.IsAbsoluteUri ? uri.AbsolutePath : request.Source.Split('?', '#')[0];
            var ext = Path.GetExtension(path);
            return ValueTask.FromResult<ImageSourceStream?>(
                new ImageSourceStream(stream, fileExtension: string.IsNullOrEmpty(ext) ? null : ext));
        }
        catch {
            return ValueTask.FromResult<ImageSourceStream?>(null);
        }
    }
}
