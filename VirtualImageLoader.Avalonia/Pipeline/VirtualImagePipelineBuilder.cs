using System;
using System.Collections.Generic;
using System.Net.Http;
using VirtualImageLoader.Avalonia.Caching;
using VirtualImageLoader.Avalonia.Formats;
using VirtualImageLoader.Avalonia.Sources;

namespace VirtualImageLoader.Avalonia.Pipeline;

/// <summary>
/// Fluent builder for configuring a <see cref="VirtualImagePipeline"/>.
/// </summary>
public sealed class VirtualImagePipelineBuilder {
    private readonly List<ISourceProvider> _extraProviders = new();
    private readonly ImageDecoderRegistry _decoderRegistry = ImageDecoderRegistry.CreateDefault();
    private readonly List<Action<ImageDecoderRegistry>> _decoderConfigurators = new();
    private IImageMemoryStore? _memoryStore;
    private MemoryCacheOptions? _memoryCacheOptions;
    private bool _disableMemoryCache;
    private IByteCache? _byteCache;
    private DiskByteCacheOptions? _diskCacheOptions;
    private HttpClient? _httpClient;
    private bool _disposeHttpClient;
    private bool _useDefaultProviders = true;
    private int _maxConcurrentLoads = 6;
    private int _maxConcurrentDecodes = 4;
    private bool _built;

    private VirtualImagePipelineBuilder() {
    }

    public static VirtualImagePipelineBuilder Create() => new();

    public VirtualImagePipelineBuilder UseMemoryCache(MemoryCacheOptions options) {
        EnsureNotBuilt();
        _memoryCacheOptions = options ?? throw new ArgumentNullException(nameof(options));
        _memoryStore = null;
        _disableMemoryCache = false;
        return this;
    }

    public VirtualImagePipelineBuilder UseMemoryStore(IImageMemoryStore memoryStore) {
        EnsureNotBuilt();
        _memoryStore = memoryStore ?? throw new ArgumentNullException(nameof(memoryStore));
        _disableMemoryCache = false;
        return this;
    }

    public VirtualImagePipelineBuilder DisableMemoryCache() {
        EnsureNotBuilt();
        _disableMemoryCache = true;
        _memoryStore = null;
        return this;
    }

    public VirtualImagePipelineBuilder UseDiskCache(string directory) {
        return UseDiskCache(new DiskByteCacheOptions { Directory = directory });
    }

    public VirtualImagePipelineBuilder UseDiskCache(DiskByteCacheOptions options) {
        EnsureNotBuilt();
        _diskCacheOptions = options ?? throw new ArgumentNullException(nameof(options));
        _byteCache = null;
        return this;
    }

    public VirtualImagePipelineBuilder UseByteCache(IByteCache? byteCache) {
        EnsureNotBuilt();
        _byteCache = byteCache;
        _diskCacheOptions = null;
        return this;
    }

    public VirtualImagePipelineBuilder AddFormatDecoder(IImageFormatDecoder decoder, bool replaceSameFormatId = true) {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(decoder);
        _decoderRegistry.Register(decoder, replaceSameFormatId);
        return this;
    }

    public VirtualImagePipelineBuilder ConfigureDecoders(Action<ImageDecoderRegistry> configure) {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(configure);
        _decoderConfigurators.Add(configure);
        return this;
    }

    public VirtualImagePipelineBuilder AddSourceProvider(ISourceProvider provider) {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(provider);
        _extraProviders.Add(provider);
        return this;
    }

    public VirtualImagePipelineBuilder ReplaceDefaultSourceProviders(params ISourceProvider[] providers) {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(providers);
        _useDefaultProviders = false;
        _extraProviders.Clear();
        _extraProviders.AddRange(providers);
        return this;
    }

    public VirtualImagePipelineBuilder UseHttpClient(HttpClient httpClient, bool disposeWithPipeline = false) {
        EnsureNotBuilt();
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _disposeHttpClient = disposeWithPipeline;
        return this;
    }

    public VirtualImagePipelineBuilder WithConcurrency(int maxConcurrentLoads, int maxConcurrentDecodes) {
        EnsureNotBuilt();
        if (maxConcurrentLoads <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentLoads));
        if (maxConcurrentDecodes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentDecodes));
        _maxConcurrentLoads = maxConcurrentLoads;
        _maxConcurrentDecodes = maxConcurrentDecodes;
        return this;
    }

    public VirtualImagePipeline Build() {
        EnsureNotBuilt();
        _built = true;

        var owned = new List<IDisposable>();
        var providers = new List<ISourceProvider>(_extraProviders);

        if (_useDefaultProviders) {
            var httpClient = _httpClient;
            if (httpClient is null) {
                httpClient = new HttpClient();
                owned.Add(httpClient);
            }
            else if (_disposeHttpClient) {
                owned.Add(httpClient);
            }

            providers.Add(new DataUriSourceProvider());
            providers.Add(new LocalFileSourceProvider());
            providers.Add(new StorageFileSourceProvider());
            providers.Add(new AvaloniaAssetSourceProvider());
            providers.Add(new HttpSourceProvider(httpClient));
        }

        foreach (var configure in _decoderConfigurators)
            configure(_decoderRegistry);

        var memoryStore = _disableMemoryCache
            ? new NoOpMemoryStore()
            : _memoryStore ?? new MemoryImageStore(_memoryCacheOptions);

        var byteCache = _byteCache ?? (_diskCacheOptions is not null ? new DiskByteCache(_diskCacheOptions) : null);

        return new VirtualImagePipeline(
            providers,
            _decoderRegistry,
            memoryStore,
            byteCache,
            _maxConcurrentLoads,
            _maxConcurrentDecodes,
            owned);
    }

    private void EnsureNotBuilt() {
        if (_built)
            throw new InvalidOperationException("Pipeline has already been built.");
    }
}
