using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using VirtualImageLoader.Avalonia.Formats;
using VirtualImageLoader.Avalonia.Leases;

namespace VirtualImageLoader.Avalonia.Caching;

/// <summary>
/// Byte-budgeted, O(1) LRU memory cache with deterministic resource disposal and shared cancellation.
/// Eliminates unbounded queue growth, stale count drift, and uncancelled abandoned downloads.
/// </summary>
public sealed class MemoryImageStore : IImageMemoryStore {
    private readonly object _gate = new();
    private readonly Dictionary<ImageCacheKey, CacheSlot> _slots = new();
    private readonly LinkedList<CacheSlot> _lru = new();
    private readonly MemoryCacheOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ITimer? _cleanupTimer;
    private long _currentStrongBytes;
    private bool _disposed;

    public MemoryImageStore(MemoryCacheOptions? options = null)
        : this(options ?? new MemoryCacheOptions(), TimeProvider.System) {
    }

    internal MemoryImageStore(MemoryCacheOptions options, TimeProvider timeProvider) {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _options.Validate();
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

        if (_options.AbsoluteExpiration is not null || _options.SlidingExpiration is not null) {
            var period = ComputeCleanupPeriod();
            _cleanupTimer = _timeProvider.CreateTimer(OnCleanupTimer, null, period, period);
        }
    }

    public long CurrentMemoryBytes {
        get {
            lock (_gate)
                return _currentStrongBytes;
        }
    }

    public int Count {
        get {
            lock (_gate)
                return _lru.Count;
        }
    }

    internal int TrackedSlotCount {
        get {
            lock (_gate)
                return _slots.Count;
        }
    }

    public async Task<IImageHandle?> GetOrLoadAsync(
        ImageCacheKey key,
        Func<CancellationToken, Task<DecodedImageResult?>> factory,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrEmpty(key.Source))
            throw new ArgumentException("Source cannot be empty.", nameof(key));
        ArgumentNullException.ThrowIfNull(factory);
        cancellationToken.ThrowIfCancellationRequested();

        CacheSlot slot;
        InFlightLoad inFlight;
        var shouldStart = false;

        lock (_gate) {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var now = _timeProvider.GetUtcNow();

            if (_slots.TryGetValue(key, out var existing)) {
                if (existing.Resource is not null) {
                    if (IsExpiredLocked(existing, now)) {
                        DetachLookupAndEvictStrongLocked(existing);
                    }
                    else {
                        if (existing.InStrongCache) {
                            TouchLocked(existing, now);
                        }
                        else if (HasSpareCapacityForPromotionLocked(existing.Resource.EstimatedBytes)) {
                            AddToStrongCacheLocked(existing, now);
                        }

                        existing.ActiveHandles++;
                        return CreateHandle(existing);
                    }
                }
                else if (existing.InFlight is not null && !existing.InFlight.Detached && !existing.InFlight.CancelledByWaiters) {
                    slot = existing;
                    inFlight = existing.InFlight;
                    inFlight.WaiterCount++;
                    goto AwaitInFlight;
                }
                else {
                    DetachLookupAndEvictStrongLocked(existing);
                }
            }

            slot = new CacheSlot(key);
            inFlight = new InFlightLoad();
            slot.InFlight = inFlight;
            inFlight.WaiterCount = 1;
            _slots[key] = slot;
            shouldStart = true;
        }

    AwaitInFlight:
        if (shouldStart)
            _ = ExecuteInFlightAsync(slot, inFlight, factory);

        DecodedImageResult? loaded;
        try {
            loaded = await inFlight.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch {
            List<DecodedImageResult>? toDispose = null;
            lock (_gate) {
                inFlight.WaiterCount--;
                if (!inFlight.Completed) {
                    if (inFlight.WaiterCount == 0) {
                        inFlight.CancelledByWaiters = true;
                        if (ReferenceEquals(slot.InFlight, inFlight))
                            slot.InFlight = null;
                        if (_slots.TryGetValue(key, out var cur) && ReferenceEquals(cur, slot) && slot.Resource is null) {
                            _slots.Remove(key);
                            slot.DetachedFromLookup = true;
                        }
                        try {
                            inFlight.SharedCts.Cancel();
                        }
                        catch {
                        }
                    }
                }
                else if (inFlight.WaiterCount == 0 && !slot.InStrongCache && slot.ActiveHandles == 0 && slot.Resource is not null) {
                    toDispose ??= new List<DecodedImageResult>(1);
                    toDispose.Add(slot.Resource);
                    slot.Resource = null;
                    if (_slots.TryGetValue(key, out var cur) && ReferenceEquals(cur, slot))
                        _slots.Remove(key);
                    slot.DetachedFromLookup = true;
                }
            }

            DisposeResources(toDispose);
            throw;
        }

        lock (_gate) {
            inFlight.WaiterCount--;
            if (_disposed || loaded is null || slot.Resource is null) {
                if (inFlight.WaiterCount == 0 && !slot.InStrongCache && slot.ActiveHandles == 0 && slot.Resource is not null) {
                    var res = slot.Resource;
                    slot.Resource = null;
                    if (_slots.TryGetValue(key, out var cur) && ReferenceEquals(cur, slot))
                        _slots.Remove(key);
                    slot.DetachedFromLookup = true;
                    res.Dispose();
                }
                return null;
            }

            slot.ActiveHandles++;
            return CreateHandle(slot);
        }
    }

    private async Task ExecuteInFlightAsync(
        CacheSlot slot,
        InFlightLoad inFlight,
        Func<CancellationToken, Task<DecodedImageResult?>> factory) {
        DecodedImageResult? result = null;
        Exception? failure = null;

        try {
            result = await factory(inFlight.SharedCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) {
            failure = ex;
        }

        DecodedImageResult? immediateDispose = null;
        List<DecodedImageResult>? evictedDispose = null;

        lock (_gate) {
            inFlight.Completed = true;
            if (ReferenceEquals(slot.InFlight, inFlight))
                slot.InFlight = null;

            if (failure is not null || result is null || _disposed || inFlight.CancelledByWaiters || inFlight.WaiterCount == 0) {
                immediateDispose = result;
                result = null;
                if (slot.Resource is null && slot.ActiveHandles == 0 && !slot.InStrongCache) {
                    if (_slots.TryGetValue(slot.Key, out var cur) && ReferenceEquals(cur, slot))
                        _slots.Remove(slot.Key);
                    slot.DetachedFromLookup = true;
                }
            }
            else if (inFlight.Detached) {
                // Clear() happened while loading: keep resource alive only until current waiters release handles.
                slot.Resource = result;
                slot.DetachedFromLookup = true;
            }
            else {
                var now = _timeProvider.GetUtcNow();
                slot.Resource = result;
                slot.CreatedAt = now;
                slot.LastAccessedAt = now;

                if (CanFitInStrongCacheLocked(result.EstimatedBytes)) {
                    AddToStrongCacheLocked(slot, now);
                    evictedDispose = EvictToBudgetLocked(protectedSlot: slot);
                }
                else {
                    // Too big for strong cache budget: stays active-only while displayed, disposed on last release.
                    if (_slots.TryGetValue(slot.Key, out var cur) && ReferenceEquals(cur, slot))
                        _slots.Remove(slot.Key);
                    slot.DetachedFromLookup = true;
                }
            }
        }

        inFlight.SharedCts.Dispose();
        immediateDispose?.Dispose();
        DisposeResources(evictedDispose);

        if (failure is not null)
            inFlight.Completion.TrySetException(failure);
        else
            inFlight.Completion.TrySetResult(result);
    }

    public void TrimMemory(double ratio = 1.0) {
        if (double.IsNaN(ratio) || ratio < 0)
            throw new ArgumentOutOfRangeException(nameof(ratio));
        if (ratio == 0)
            return;

        List<DecodedImageResult>? toDispose = null;
        lock (_gate) {
            if (_disposed || _lru.Count == 0)
                return;

            var clamped = Math.Min(1.0, ratio);
            var evictCount = Math.Max(1, (int)Math.Ceiling(_lru.Count * clamped));
            for (var i = 0; i < evictCount && _lru.Last is { } tailNode; i++) {
                var slot = tailNode.Value;
                var disposed = EvictFromStrongCacheLocked(slot);
                if (disposed is not null) {
                    toDispose ??= new List<DecodedImageResult>();
                    toDispose.Add(disposed);
                }
            }
        }

        DisposeResources(toDispose);
    }

    public void Clear() {
        List<DecodedImageResult>? toDispose = null;
        lock (_gate) {
            if (_disposed)
                return;

            var snapshot = new List<CacheSlot>(_slots.Values);
            foreach (var slot in snapshot) {
                if (slot.InFlight is not null)
                    slot.InFlight.Detached = true;

                var disposed = DetachLookupAndEvictStrongLocked(slot);
                if (disposed is not null) {
                    toDispose ??= new List<DecodedImageResult>();
                    toDispose.Add(disposed);
                }
            }

            _lru.Clear();
            _currentStrongBytes = 0;
        }

        DisposeResources(toDispose);
    }

    public void Dispose() {
        List<DecodedImageResult>? toDispose = null;
        List<CancellationTokenSource>? ctsList = null;

        lock (_gate) {
            if (_disposed)
                return;

            _disposed = true;
            _cleanupTimer?.Dispose();

            var snapshot = new List<CacheSlot>(_slots.Values);
            foreach (var slot in snapshot) {
                if (slot.InFlight is not null) {
                    slot.InFlight.Detached = true;
                    ctsList ??= new List<CancellationTokenSource>();
                    ctsList.Add(slot.InFlight.SharedCts);
                }

                var disposed = DetachLookupAndEvictStrongLocked(slot);
                if (disposed is not null) {
                    toDispose ??= new List<DecodedImageResult>();
                    toDispose.Add(disposed);
                }
            }

            _lru.Clear();
            _slots.Clear();
            _currentStrongBytes = 0;
        }

        if (ctsList is not null) {
            foreach (var cts in ctsList) {
                try {
                    cts.Cancel();
                }
                catch {
                }
            }
        }

        DisposeResources(toDispose);
    }

    private SharedImageHandle CreateHandle(CacheSlot slot) {
        var res = slot.Resource!;
        return new SharedImageHandle(res.Image, res.PixelSize, res.EstimatedBytes, res.FormatId, () => ReleaseHandle(slot));
    }

    private void ReleaseHandle(CacheSlot slot) {
        DecodedImageResult? toDispose = null;
        lock (_gate) {
            if (slot.ActiveHandles > 0)
                slot.ActiveHandles--;

            if (slot.ActiveHandles == 0 && slot.InFlight is null) {
                var expired = !_disposed && slot.InStrongCache && IsExpiredLocked(slot, _timeProvider.GetUtcNow());
                if (_disposed || !slot.InStrongCache || slot.DetachedFromLookup || expired) {
                    toDispose = DetachLookupAndEvictStrongLocked(slot);
                }
            }
        }

        toDispose?.Dispose();
    }

    private void OnCleanupTimer(object? state) {
        List<DecodedImageResult>? toDispose = null;
        lock (_gate) {
            if (_disposed || _lru.Count == 0)
                return;

            var now = _timeProvider.GetUtcNow();
            var node = _lru.Last;
            while (node is not null) {
                var prev = node.Previous;
                var slot = node.Value;
                if (IsExpiredLocked(slot, now)) {
                    var res = DetachLookupAndEvictStrongLocked(slot);
                    if (res is not null) {
                        toDispose ??= new List<DecodedImageResult>();
                        toDispose.Add(res);
                    }
                }

                node = prev;
            }
        }

        DisposeResources(toDispose);
    }

    private bool CanFitInStrongCacheLocked(long estimatedBytes) {
        if (_options.MaxMemoryBytes is { } maxBytes && estimatedBytes > maxBytes)
            return false;
        return true;
    }

    private bool HasSpareCapacityForPromotionLocked(long estimatedBytes) {
        if (_options.MaxEntries is { } maxEntries && _lru.Count + 1 > maxEntries)
            return false;
        if (_options.MaxMemoryBytes is { } maxBytes && _currentStrongBytes + estimatedBytes > maxBytes)
            return false;
        return true;
    }

    private void AddToStrongCacheLocked(CacheSlot slot, DateTimeOffset now) {
        if (slot.InStrongCache || slot.Resource is null)
            return;

        slot.CreatedAt = slot.CreatedAt == default ? now : slot.CreatedAt;
        slot.LastAccessedAt = now;
        slot.InStrongCache = true;
        slot.LruNode = _lru.AddFirst(slot);
        _currentStrongBytes += slot.Resource.EstimatedBytes;
    }

    private void TouchLocked(CacheSlot slot, DateTimeOffset now) {
        if (_options.SlidingExpiration is not null && !IsAbsoluteExpiredLocked(slot, now))
            slot.LastAccessedAt = now;

        if (slot.LruNode is not null && !ReferenceEquals(_lru.First, slot.LruNode)) {
            _lru.Remove(slot.LruNode);
            _lru.AddFirst(slot.LruNode);
        }
    }

    private List<DecodedImageResult>? EvictToBudgetLocked(CacheSlot? protectedSlot) {
        List<DecodedImageResult>? toDispose = null;

        while (NeedsEvictionLocked()) {
            var candidateNode = _lru.Last;
            if (candidateNode is null)
                break;

            if (ReferenceEquals(candidateNode.Value, protectedSlot)) {
                candidateNode = candidateNode.Previous;
                if (candidateNode is null)
                    break;
            }

            var evicted = EvictFromStrongCacheLocked(candidateNode.Value);
            if (evicted is not null) {
                toDispose ??= new List<DecodedImageResult>();
                toDispose.Add(evicted);
            }
        }

        return toDispose;
    }

    private bool NeedsEvictionLocked() {
        if (_options.MaxEntries is { } maxEntries && _lru.Count > maxEntries)
            return true;
        if (_options.MaxMemoryBytes is { } maxBytes && _currentStrongBytes > maxBytes)
            return true;
        return false;
    }

    private DecodedImageResult? EvictFromStrongCacheLocked(CacheSlot slot) {
        if (slot.InStrongCache) {
            slot.InStrongCache = false;
            if (slot.LruNode is not null) {
                _lru.Remove(slot.LruNode);
                slot.LruNode = null;
            }

            if (slot.Resource is not null)
                _currentStrongBytes = Math.Max(0, _currentStrongBytes - slot.Resource.EstimatedBytes);
        }

        if (slot.ActiveHandles == 0 && slot.InFlight is null) {
            if (!slot.DetachedFromLookup &&
                _slots.TryGetValue(slot.Key, out var cur) &&
                ReferenceEquals(cur, slot)) {
                _slots.Remove(slot.Key);
            }

            slot.DetachedFromLookup = true;
            var res = slot.Resource;
            slot.Resource = null;
            return res;
        }

        return null;
    }

    private DecodedImageResult? DetachLookupAndEvictStrongLocked(CacheSlot slot) {
        if (!slot.DetachedFromLookup &&
            _slots.TryGetValue(slot.Key, out var cur) &&
            ReferenceEquals(cur, slot)) {
            _slots.Remove(slot.Key);
        }

        slot.DetachedFromLookup = true;
        return EvictFromStrongCacheLocked(slot);
    }

    private bool IsExpiredLocked(CacheSlot slot, DateTimeOffset now) {
        return IsAbsoluteExpiredLocked(slot, now) ||
               (_options.SlidingExpiration is { } sliding && now - slot.LastAccessedAt >= sliding);
    }

    private bool IsAbsoluteExpiredLocked(CacheSlot slot, DateTimeOffset now) {
        return _options.AbsoluteExpiration is { } absolute && now - slot.CreatedAt >= absolute;
    }

    private TimeSpan ComputeCleanupPeriod() {
        var baseSpan = _options.AbsoluteExpiration ?? _options.SlidingExpiration ?? TimeSpan.FromMinutes(1);
        var halfTicks = Math.Max(baseSpan.Ticks / 2, TimeSpan.FromMilliseconds(50).Ticks);
        var period = TimeSpan.FromTicks(halfTicks);
        return period > TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : period;
    }

    private static void DisposeResources(List<DecodedImageResult>? list) {
        if (list is null)
            return;

        foreach (var item in list)
            item.Dispose();
    }

    private sealed class CacheSlot {
        public CacheSlot(ImageCacheKey key) {
            Key = key;
        }

        public ImageCacheKey Key { get; }
        public DecodedImageResult? Resource;
        public InFlightLoad? InFlight;
        public LinkedListNode<CacheSlot>? LruNode;
        public int ActiveHandles;
        public bool InStrongCache;
        public bool DetachedFromLookup;
        public DateTimeOffset CreatedAt;
        public DateTimeOffset LastAccessedAt;
    }

    private sealed class InFlightLoad {
        public CancellationTokenSource SharedCts { get; } = new();
        public TaskCompletionSource<DecodedImageResult?> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int WaiterCount;
        public bool Completed;
        public bool CancelledByWaiters;
        public bool Detached;
    }
}
