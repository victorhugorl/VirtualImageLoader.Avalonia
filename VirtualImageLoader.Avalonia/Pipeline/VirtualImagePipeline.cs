using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VirtualImageLoader.Avalonia.Caching;
using VirtualImageLoader.Avalonia.Formats;
using VirtualImageLoader.Avalonia.Leases;
using VirtualImageLoader.Avalonia.Sources;

namespace VirtualImageLoader.Avalonia.Pipeline;

/// <summary>
/// Orchestrates source resolution, streaming disk cache, priority-scheduled decoding,
/// format sniffing, and memory-bounded handle management.
/// </summary>
public sealed class VirtualImagePipeline : IImageLoaderService {
    private static readonly object DefaultGate = new();
    private static IImageLoaderService? s_default;
    private static bool s_defaultOwnedByLibrary;

    private readonly IReadOnlyList<ISourceProvider> _sourceProviders;
    private readonly ImageDecoderRegistry _decoderRegistry;
    private readonly IImageMemoryStore _memoryStore;
    private readonly IByteCache? _byteCache;
    private readonly PriorityAsyncLimiter _fetchLimiter;
    private readonly PriorityAsyncLimiter _decodeLimiter;
    private readonly IReadOnlyList<IDisposable> _ownedResources;
    private bool _disposed;

    internal VirtualImagePipeline(
        IReadOnlyList<ISourceProvider> sourceProviders,
        ImageDecoderRegistry decoderRegistry,
        IImageMemoryStore memoryStore,
        IByteCache? byteCache,
        int maxConcurrentLoads,
        int maxConcurrentDecodes,
        IReadOnlyList<IDisposable> ownedResources) {
        _sourceProviders = sourceProviders.OrderBy(static p => p.Order).ToArray();
        _decoderRegistry = decoderRegistry ?? throw new ArgumentNullException(nameof(decoderRegistry));
        _memoryStore = memoryStore ?? throw new ArgumentNullException(nameof(memoryStore));
        _byteCache = byteCache;
        _fetchLimiter = new PriorityAsyncLimiter(maxConcurrentLoads);
        _decodeLimiter = new PriorityAsyncLimiter(maxConcurrentDecodes);
        _ownedResources = ownedResources;
    }

    /// <summary>
    /// Gets the global default pipeline (lazily initialized with bounded 64 MB RAM cache).
    /// </summary>
    public static IImageLoaderService Default {
        get {
            lock (DefaultGate) {
                if (s_default is null) {
                    s_default = VirtualImagePipelineBuilder.Create().Build();
                    s_defaultOwnedByLibrary = true;
                }

                return s_default;
            }
        }
    }

    /// <summary>
    /// Replaces the global default pipeline and optionally disposes the previous one to prevent leaks.
    /// </summary>
    public static void SetDefault(IImageLoaderService pipeline, bool disposePrevious = true) {
        ArgumentNullException.ThrowIfNull(pipeline);

        IImageLoaderService? previous;
        lock (DefaultGate) {
            previous = s_default;
            if (ReferenceEquals(previous, pipeline))
                return;

            s_default = pipeline;
            s_defaultOwnedByLibrary = false;
        }

        if (disposePrevious)
            previous?.Dispose();
    }

    public static void ResetDefault(bool disposePrevious = true) {
        IImageLoaderService? previous;
        lock (DefaultGate) {
            previous = s_default;
            s_default = null;
            s_defaultOwnedByLibrary = false;
        }

        if (disposePrevious || s_defaultOwnedByLibrary)
            previous?.Dispose();
    }

    public IImageMemoryStore MemoryStore => _memoryStore;

    public ImageDecoderRegistry Decoders => _decoderRegistry;

    public Task<IImageHandle?> LoadAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var key = CreateCacheKey(request);
        return _memoryStore.GetOrLoadAsync(
            key,
            sharedToken => FetchAndDecodeAsync(request, key, sharedToken),
            cancellationToken);
    }

    public void TrimMemory(double ratio = 1.0) {
        _memoryStore.TrimMemory(ratio);
    }

    public void ClearMemory() {
        _memoryStore.Clear();
    }

    public void Dispose() {
        if (_disposed)
            return;

        _disposed = true;
        _fetchLimiter.Dispose();
        _decodeLimiter.Dispose();
        _memoryStore.Dispose();
        foreach (var item in _ownedResources)
            item.Dispose();
    }

    private async Task<DecodedImageResult?> FetchAndDecodeAsync(
        ImageFetchRequest request,
        ImageCacheKey key,
        CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();

        string? contentType = null;
        string? extension = ExtractExtension(request.Source);
        Stream? payloadStream = null;
        ImageSourceStream? ownedOpened = null;

        try {
            if (_byteCache is not null && IsNetworkUri(request.Source)) {
                payloadStream = await _byteCache.TryOpenReadAsync(key.ToDiskKey(), cancellationToken)
                    .ConfigureAwait(false);
            }

            if (payloadStream is null) {
                using var fetchPermit = await _fetchLimiter.EnterAsync(request.Priority, cancellationToken)
                    .ConfigureAwait(false);

                var opened = await OpenFromProvidersAsync(request, cancellationToken)
                    .ConfigureAwait(false);
                if (opened is null)
                    return null;

                contentType = opened.ContentType;
                extension ??= opened.FileExtension;

                if (_byteCache is not null && opened.IsCacheableNetworkSource) {
                    try {
                        payloadStream = await _byteCache.StoreAndOpenReadAsync(
                            key.ToDiskKey(),
                            opened.Stream,
                            cancellationToken).ConfigureAwait(false);
                    }
                    finally {
                        await opened.DisposeAsync().ConfigureAwait(false);
                    }
                }
                else if (opened.Stream.CanSeek) {
                    ownedOpened = opened;
                    payloadStream = opened.Stream;
                }
                else {
                    try {
                        payloadStream = await CopyToSeekableStreamAsync(opened.Stream, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    finally {
                        await opened.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }

            using var decodePermit = await _decodeLimiter.EnterAsync(request.Priority, cancellationToken)
                .ConfigureAwait(false);

            if (!payloadStream.CanSeek) {
                var seekable = await CopyToSeekableStreamAsync(payloadStream, cancellationToken).ConfigureAwait(false);
                await payloadStream.DisposeAsync().ConfigureAwait(false);
                payloadStream = seekable;
            }

            var probe = await ProbeAsync(
                payloadStream,
                request.Source,
                contentType,
                extension,
                request.FormatHint,
                cancellationToken).ConfigureAwait(false);

            var decoder = _decoderRegistry.Resolve(probe);
            if (decoder is null)
                return null;

            payloadStream.Position = 0;
            var decodeContext = new ImageDecodeContext(
                payloadStream,
                probe,
                request.DecodeWidth,
                request.DecodeHeight,
                cancellationToken);

            var result = await decoder.DecodeAsync(decodeContext).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested) {
                result.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return result;
        }
        finally {
            if (ownedOpened is not null)
                await ownedOpened.DisposeAsync().ConfigureAwait(false);
            else if (payloadStream is not null)
                await payloadStream.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<ImageSourceStream?> OpenFromProvidersAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken) {
        foreach (var provider in _sourceProviders) {
            cancellationToken.ThrowIfCancellationRequested();
            var stream = await provider.OpenAsync(request, cancellationToken).ConfigureAwait(false);
            if (stream is not null)
                return stream;
        }

        return null;
    }

    private static async Task<MemoryStream> CopyToSeekableStreamAsync(
        Stream source,
        CancellationToken cancellationToken) {
        var capacity = source.CanSeek && source.Length > 0 && source.Length < int.MaxValue
            ? (int)source.Length
            : 0;
        var ms = capacity > 0 ? new MemoryStream(capacity) : new MemoryStream();
        try {
            await source.CopyToAsync(ms, 65536, cancellationToken).ConfigureAwait(false);
            ms.Position = 0;
            return ms;
        }
        catch {
            await ms.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<ImageFormatProbe> ProbeAsync(
        Stream stream,
        string source,
        string? contentType,
        string? extension,
        string? formatHint,
        CancellationToken cancellationToken) {
        var buffer = new byte[512];
        var totalRead = 0;
        stream.Position = 0;

        while (totalRead < buffer.Length) {
            var read = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
                break;
            totalRead += read;
        }

        stream.Position = 0;
        return new ImageFormatProbe(
            source,
            buffer.AsMemory(0, totalRead),
            contentType,
            extension,
            formatHint);
    }

    private static ImageCacheKey CreateCacheKey(ImageFetchRequest request) {
        return new ImageCacheKey(
            request.Source,
            request.BaseUri?.AbsoluteUri,
            request.DecodeWidth,
            request.DecodeHeight);
    }

    private static bool IsNetworkUri(string source) {
        return Uri.TryCreate(source, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private static string? ExtractExtension(string source) {
        if (Uri.TryCreate(source, UriKind.Absolute, out var abs)) {
            var ext = Path.GetExtension(abs.AbsolutePath);
            return string.IsNullOrEmpty(ext) ? null : ext;
        }

        var clean = source.Split('?', '#')[0];
        var relExt = Path.GetExtension(clean);
        return string.IsNullOrEmpty(relExt) ? null : relExt;
    }
}
