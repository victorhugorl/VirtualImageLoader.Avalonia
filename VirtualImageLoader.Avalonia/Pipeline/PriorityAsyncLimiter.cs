using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using VirtualImageLoader.Avalonia.Sources;

namespace VirtualImageLoader.Avalonia.Pipeline;

/// <summary>
/// Priority-aware async concurrency limiter that lets visible viewport requests jump ahead of prefetch work.
/// </summary>
internal sealed class PriorityAsyncLimiter : IDisposable {
    private readonly object _gate = new();
    private readonly LinkedList<Waiter>[] _queues = [new(), new(), new()];
    private int _available;
    private bool _disposed;

    public PriorityAsyncLimiter(int maxConcurrency) {
        if (maxConcurrency <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrency));
        _available = maxConcurrency;
    }

    public ValueTask<Permit> EnterAsync(ImageLoadPriority priority, CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();

        Waiter waiter;
        lock (_gate) {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_available > 0) {
                _available--;
                return ValueTask.FromResult(new Permit(this));
            }

            waiter = new Waiter(this, priority);
            var index = ClampPriority(priority);
            waiter.Node = _queues[index].AddLast(waiter);
        }

        if (cancellationToken.CanBeCanceled) {
            waiter.Registration = cancellationToken.Register(
                static state => ((Waiter)state!).Cancel(),
                waiter);
        }

        return new ValueTask<Permit>(waiter.Task);
    }

    private void Release() {
        Waiter? next = null;
        lock (_gate) {
            if (_disposed)
                return;

            for (var p = _queues.Length - 1; p >= 0; p--) {
                var queue = _queues[p];
                while (queue.First is { } first) {
                    queue.RemoveFirst();
                    first.Value.Node = null;
                    if (first.Value.TryClaimForGrant()) {
                        next = first.Value;
                        break;
                    }
                }

                if (next is not null)
                    break;
            }

            if (next is null)
                _available++;
        }

        next?.CompleteGrant();
    }

    private void CancelWaiter(Waiter waiter) {
        lock (_gate) {
            if (waiter.Node is not null) {
                _queues[ClampPriority(waiter.Priority)].Remove(waiter.Node);
                waiter.Node = null;
            }
        }
    }

    public void Dispose() {
        List<Waiter>? remaining = null;
        lock (_gate) {
            if (_disposed)
                return;

            _disposed = true;
            foreach (var queue in _queues) {
                while (queue.First is { } first) {
                    queue.RemoveFirst();
                    first.Value.Node = null;
                    remaining ??= new List<Waiter>();
                    remaining.Add(first.Value);
                }
            }
        }

        if (remaining is not null) {
            foreach (var w in remaining)
                w.DisposeDueToShutdown();
        }
    }

    private static int ClampPriority(ImageLoadPriority priority) {
        return Math.Clamp((int)priority, 0, 2);
    }

    internal readonly struct Permit : IDisposable {
        private readonly PriorityAsyncLimiter? _owner;

        internal Permit(PriorityAsyncLimiter owner) {
            _owner = owner;
        }

        public void Dispose() {
            _owner?.Release();
        }
    }

    private sealed class Waiter {
        private readonly PriorityAsyncLimiter _owner;
        private readonly TaskCompletionSource<Permit> _tcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _state; // 0 = waiting, 1 = granted, 2 = cancelled/disposed

        public Waiter(PriorityAsyncLimiter owner, ImageLoadPriority priority) {
            _owner = owner;
            Priority = priority;
        }

        public ImageLoadPriority Priority { get; }
        public LinkedListNode<Waiter>? Node;
        public CancellationTokenRegistration Registration;
        public Task<Permit> Task => _tcs.Task;

        public bool TryClaimForGrant() {
            return Interlocked.CompareExchange(ref _state, 1, 0) == 0;
        }

        public void CompleteGrant() {
            Registration.Dispose();
            _tcs.TrySetResult(new Permit(_owner));
        }

        public void Cancel() {
            if (Interlocked.CompareExchange(ref _state, 2, 0) != 0)
                return;

            _owner.CancelWaiter(this);
            Registration.Dispose();
            _tcs.TrySetCanceled();
        }

        public void DisposeDueToShutdown() {
            if (Interlocked.CompareExchange(ref _state, 2, 0) != 0)
                return;

            Registration.Dispose();
            _tcs.TrySetException(new ObjectDisposedException(nameof(PriorityAsyncLimiter)));
        }
    }
}
