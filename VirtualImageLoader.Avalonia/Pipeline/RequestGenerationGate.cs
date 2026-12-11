using System;
using System.Threading;
using VirtualImageLoader.Avalonia.Leases;

namespace VirtualImageLoader.Avalonia.Pipeline;

/// <summary>
/// Coordinates generation-versioned async requests and owns the active <see cref="IImageHandle"/>.
/// Includes a GC finalizer fallback so handles are released even if a host control never detaches.
/// </summary>
internal sealed class RequestGenerationGate : IDisposable {
    private readonly object _gate = new();
    private CancellationTokenSource? _activeCts;
    private IImageHandle? _activeHandle;
    private long _generation;
    private bool _disposed;

    public bool HasActiveHandle {
        get {
            lock (_gate)
                return _activeHandle is not null;
        }
    }

    public RequestToken BeginNew() {
        CancellationTokenSource? oldCts;
        IImageHandle? oldHandle;
        RequestToken token;

        lock (_gate) {
            ObjectDisposedException.ThrowIf(_disposed, this);
            oldCts = DetachCtsLocked();
            oldHandle = DetachHandleLocked();

            _activeCts = new CancellationTokenSource();
            _generation++;
            token = new RequestToken(_generation, _activeCts.Token);
        }

        Cleanup(oldCts, oldHandle);
        return token;
    }

    public bool TryCommitHandle(RequestToken token, IImageHandle? handle) {
        IImageHandle? previous = null;
        var accepted = false;

        lock (_gate) {
            if (!_disposed && IsCurrentLocked(token)) {
                previous = DetachHandleLocked();
                _activeHandle = handle;
                accepted = true;
            }
        }

        if (accepted)
            SafeDisposeHandle(previous);
        else
            SafeDisposeHandle(handle);

        return accepted;
    }

    public bool TryComplete(RequestToken token) {
        CancellationTokenSource? cts = null;
        var ok = false;

        lock (_gate) {
            if (!_disposed && IsCurrentLocked(token)) {
                cts = DetachCtsLocked();
                ok = true;
            }
        }

        cts?.Dispose();
        return ok;
    }

    public void CancelAndRelease() {
        CancellationTokenSource? oldCts;
        IImageHandle? oldHandle;

        lock (_gate) {
            if (_disposed)
                return;

            _generation++;
            oldCts = DetachCtsLocked();
            oldHandle = DetachHandleLocked();
        }

        Cleanup(oldCts, oldHandle);
    }

    public void Dispose() {
        DisposeCore(suppressFinalize: true);
    }

    ~RequestGenerationGate() {
        DisposeCore(suppressFinalize: false);
    }

    private void DisposeCore(bool suppressFinalize) {
        CancellationTokenSource? oldCts;
        IImageHandle? oldHandle;

        lock (_gate) {
            if (_disposed)
                return;

            _disposed = true;
            _generation++;
            oldCts = DetachCtsLocked();
            oldHandle = DetachHandleLocked();
        }

        if (suppressFinalize)
            GC.SuppressFinalize(this);

        if (suppressFinalize) {
            Cleanup(oldCts, oldHandle);
        }
        else {
            ThreadPool.QueueUserWorkItem(static state => {
                var tuple = ((CancellationTokenSource? cts, IImageHandle? handle))state!;
                Cleanup(tuple.cts, tuple.handle);
            }, (oldCts, oldHandle));
        }
    }

    private bool IsCurrentLocked(RequestToken token) {
        return _activeCts is not null &&
               token.Generation == _generation &&
               !token.CancellationToken.IsCancellationRequested;
    }

    private CancellationTokenSource? DetachCtsLocked() {
        var cts = _activeCts;
        _activeCts = null;
        return cts;
    }

    private IImageHandle? DetachHandleLocked() {
        var h = _activeHandle;
        _activeHandle = null;
        return h;
    }

    private static void Cleanup(CancellationTokenSource? cts, IImageHandle? handle) {
        if (cts is not null) {
            try {
                cts.Cancel();
            }
            catch {
            }
            finally {
                cts.Dispose();
            }
        }

        SafeDisposeHandle(handle);
    }

    private static void SafeDisposeHandle(IImageHandle? handle) {
        try {
            handle?.Dispose();
        }
        catch {
        }
    }

    internal readonly record struct RequestToken(long Generation, CancellationToken CancellationToken);
}
