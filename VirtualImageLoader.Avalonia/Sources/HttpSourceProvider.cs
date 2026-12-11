using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace VirtualImageLoader.Avalonia.Sources;

/// <summary>
/// Downloads HTTP/HTTPS image streams while tying <see cref="HttpResponseMessage"/> disposal to stream lifetime.
/// </summary>
public sealed class HttpSourceProvider : ISourceProvider {
    private readonly HttpClient _httpClient;

    public HttpSourceProvider(HttpClient httpClient) {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public int Order => 1000;

    public async ValueTask<ImageSourceStream?> OpenAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken = default) {
        if (!Uri.TryCreate(request.Source, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) {
            return null;
        }

        var response = await _httpClient.GetAsync(
            uri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        try {
            response.EnsureSuccessStatusCode();
            var contentType = response.Content.Headers.ContentType?.MediaType;
            var ext = Path.GetExtension(uri.AbsolutePath);
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);

            return new ImageSourceStream(
                stream,
                contentType: contentType,
                fileExtension: string.IsNullOrEmpty(ext) ? null : ext,
                isCacheableNetworkSource: true,
                extraOwner: response);
        }
        catch {
            response.Dispose();
            throw;
        }
    }
}
