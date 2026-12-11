using System;
using System.IO;
using System.Threading.Tasks;

namespace VirtualImageLoader.Avalonia.Sources;

/// <summary>
/// Wraps a resolved image byte stream together with source metadata and deterministic cleanup.
/// </summary>
public sealed class ImageSourceStream : IDisposable, IAsyncDisposable {
    private Stream? _stream;
    private IDisposable? _extraOwner;

    public ImageSourceStream(
        Stream stream,
        string? contentType = null,
        string? fileExtension = null,
        bool isCacheableNetworkSource = false,
        IDisposable? extraOwner = null) {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        ContentType = contentType;
        FileExtension = fileExtension;
        IsCacheableNetworkSource = isCacheableNetworkSource;
        _extraOwner = extraOwner;
    }

    public Stream Stream => _stream ?? throw new ObjectDisposedException(nameof(ImageSourceStream));

    public string? ContentType { get; }

    public string? FileExtension { get; }

    public bool IsCacheableNetworkSource { get; }

    public void Dispose() {
        _stream?.Dispose();
        _stream = null;
        _extraOwner?.Dispose();
        _extraOwner = null;
    }

    public async ValueTask DisposeAsync() {
        if (_stream is not null) {
            await _stream.DisposeAsync().ConfigureAwait(false);
            _stream = null;
        }

        if (_extraOwner is IAsyncDisposable asyncDisposable) {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            _extraOwner = null;
        }
        else {
            _extraOwner?.Dispose();
            _extraOwner = null;
        }
    }
}
