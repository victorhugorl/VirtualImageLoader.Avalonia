using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using VirtualImageLoader.Avalonia.Sources;

namespace VirtualImageLoader.Avalonia.Virtualization;

/// <summary>
/// Schedules low-priority background prefetching for upcoming virtualized items
/// and disposes handles immediately so memory stays under LRU budget.
/// </summary>
public sealed class ImagePrefetcher : IDisposable {
    private readonly IImageLoaderService _pipeline;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _inFlight = new(StringComparer.Ordinal);
    private bool _disposed;

    public ImagePrefetcher(IImageLoaderService pipeline) {
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
    }

    public int ActivePrefetchCount => _inFlight.Count;

    public Task PrefetchAsync(
        string source,
        int decodeWidth = 0,
        int decodeHeight = 0,
        CancellationToken cancellationToken = default) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(source))
            return Task.CompletedTask;

        var key = $"{source}|{decodeWidth}x{decodeHeight}";
        if (_inFlight.ContainsKey(key))
            return Task.CompletedTask;

        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (!_inFlight.TryAdd(key, linkedCts)) {
            linkedCts.Dispose();
            return Task.CompletedTask;
        }

        return RunPrefetchAsync(key, source, decodeWidth, decodeHeight, linkedCts);
    }

    public Task PrefetchRangeAsync(
        IEnumerable<string> sources,
        int decodeWidth = 0,
        int decodeHeight = 0,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(sources);
        var tasks = new List<Task>();
        foreach (var src in sources) {
            if (cancellationToken.IsCancellationRequested)
                break;
            tasks.Add(PrefetchAsync(src, decodeWidth, decodeHeight, cancellationToken));
        }

        return Task.WhenAll(tasks);
    }

    public void CancelAll() {
        foreach (var pair in _inFlight) {
            if (_inFlight.TryRemove(pair.Key, out var cts)) {
                try {
                    cts.Cancel();
                }
                catch {
                }
                finally {
                    cts.Dispose();
                }
            }
        }
    }

    public void Dispose() {
        if (_disposed)
            return;

        _disposed = true;
        CancelAll();
    }

    private async Task RunPrefetchAsync(
        string key,
        string source,
        int decodeWidth,
        int decodeHeight,
        CancellationTokenSource cts) {
        try {
            var request = new ImageFetchRequest(
                source,
                decodeWidth: decodeWidth,
                decodeHeight: decodeHeight,
                priority: ImageLoadPriority.Low);

            using var handle = await _pipeline.LoadAsync(request, cts.Token).ConfigureAwait(false);
            // Disposing handle immediately transfers item into strong LRU cache (if budget permits)
            // without pinning an active handle in memory.
        }
        catch (OperationCanceledException) {
        }
        catch {
            // Prefetch is best-effort.
        }
        finally {
            if (_inFlight.TryRemove(key, out var removed))
                removed.Dispose();
            else
                cts.Dispose();
        }
    }
}
