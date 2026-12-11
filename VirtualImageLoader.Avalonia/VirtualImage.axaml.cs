using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Logging;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.VisualTree;
using VirtualImageLoader.Avalonia.Leases;
using VirtualImageLoader.Avalonia.Pipeline;
using VirtualImageLoader.Avalonia.Sources;
using VirtualImageLoader.Avalonia.Virtualization;

namespace VirtualImageLoader.Avalonia;

/// <summary>
/// Virtualization-aware Avalonia image control with viewport gating, offscreen handle release,
/// debounce for fast scrolling, automatic pixel downsampling, and deterministic resource cleanup.
/// </summary>
public class VirtualImage : TemplatedControl, IDisposable
{
    public static readonly StyledProperty<IImageLoaderService?> PipelineProperty =
        AvaloniaProperty.Register<VirtualImage, IImageLoaderService?>(nameof(Pipeline));

    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<VirtualImage, string?>(nameof(Source));

    public static readonly StyledProperty<IImage?> PlaceholderImageProperty =
        AvaloniaProperty.Register<VirtualImage, IImage?>(nameof(PlaceholderImage));

    public static readonly StyledProperty<IImage?> FallbackImageProperty =
        AvaloniaProperty.Register<VirtualImage, IImage?>(nameof(FallbackImage));

    public static readonly StyledProperty<Stretch> StretchProperty =
        Image.StretchProperty.AddOwner<VirtualImage>();

    public static readonly StyledProperty<StretchDirection> StretchDirectionProperty =
        Image.StretchDirectionProperty.AddOwner<VirtualImage>();

    public static readonly StyledProperty<bool> AutoDecodeSizeProperty =
        AvaloniaProperty.Register<VirtualImage, bool>(nameof(AutoDecodeSize), defaultValue: true);

    public static readonly StyledProperty<int?> DecodeWidthProperty =
        AvaloniaProperty.Register<VirtualImage, int?>(nameof(DecodeWidth));

    public static readonly StyledProperty<int?> DecodeHeightProperty =
        AvaloniaProperty.Register<VirtualImage, int?>(nameof(DecodeHeight));

    public static readonly StyledProperty<int> DecodeSizeStepProperty =
        AvaloniaProperty.Register<VirtualImage, int>(nameof(DecodeSizeStep), defaultValue: 32);

    public static readonly StyledProperty<TimeSpan> DebounceDelayProperty =
        AvaloniaProperty.Register<VirtualImage, TimeSpan>(nameof(DebounceDelay), defaultValue: TimeSpan.FromMilliseconds(35));

    public static readonly StyledProperty<bool> LoadOnlyWhenInViewportProperty =
        AvaloniaProperty.Register<VirtualImage, bool>(nameof(LoadOnlyWhenInViewport), defaultValue: true);

    public static readonly StyledProperty<double> ViewportPreloadMarginProperty =
        AvaloniaProperty.Register<VirtualImage, double>(nameof(ViewportPreloadMargin), defaultValue: 120.0);

    public static readonly StyledProperty<bool> ReleaseWhenOffscreenProperty =
        AvaloniaProperty.Register<VirtualImage, bool>(nameof(ReleaseWhenOffscreen), defaultValue: true);

    public static readonly StyledProperty<ImageLoadPriority?> PriorityProperty =
        AvaloniaProperty.Register<VirtualImage, ImageLoadPriority?>(nameof(Priority));

    public static readonly StyledProperty<string?> FormatHintProperty =
        AvaloniaProperty.Register<VirtualImage, string?>(nameof(FormatHint));

    public static readonly DirectProperty<VirtualImage, bool> IsLoadingProperty =
        AvaloniaProperty.RegisterDirect<VirtualImage, bool>(
            nameof(IsLoading),
            v => v._isLoading);

    public static readonly DirectProperty<VirtualImage, ImageLoadState> StateProperty =
        AvaloniaProperty.RegisterDirect<VirtualImage, ImageLoadState>(
            nameof(State),
            v => v._state);

    public static readonly DirectProperty<VirtualImage, Exception?> FailureProperty =
        AvaloniaProperty.RegisterDirect<VirtualImage, Exception?>(
            nameof(Failure),
            v => v._failure);

    public static readonly DirectProperty<VirtualImage, IImage?> CurrentImageProperty =
        AvaloniaProperty.RegisterDirect<VirtualImage, IImage?>(
            nameof(CurrentImage),
            v => v._currentImage);

    public static readonly StyledProperty<double?> CodeWidthProperty =
        AvaloniaProperty.Register<VirtualImage, double?>(nameof(CodeWidth));

    public static readonly StyledProperty<double?> CodeHeightProperty =
        AvaloniaProperty.Register<VirtualImage, double?>(nameof(CodeHeight));

    private readonly Uri? _baseUri;
    private readonly RequestGenerationGate _gate = new();
    private readonly ParametrizedLogger? _logger;

    private IImage? _currentImage;
    private bool _isLoading;
    private ImageLoadState _state = ImageLoadState.Unloaded;
    private Exception? _failure;

    private bool _hasViewportObservation;
    private bool _isStrictlyVisible = true;
    private bool _isWithinPreloadMargin = true;
    private int _activeDecodeWidth;
    private int _activeDecodeHeight;
    private bool _disposed;

    static VirtualImage()
    {
        AffectsRender<VirtualImage>(
            CurrentImageProperty,
            PlaceholderImageProperty,
            FallbackImageProperty,
            StretchProperty,
            StretchDirectionProperty,
            CornerRadiusProperty,
            StateProperty);

        AffectsMeasure<VirtualImage>(
            CurrentImageProperty,
            PlaceholderImageProperty,
            FallbackImageProperty,
            StretchProperty,
            StretchDirectionProperty,
            StateProperty);
    }

    public VirtualImage() : this((Uri?)null)
    {
    }

    public VirtualImage(Uri? baseUri)
    {
        _baseUri = baseUri;
        _logger = Logger.TryGet(LogEventLevel.Error, "VirtualImageLoader");
        EffectiveViewportChanged += OnEffectiveViewportChanged;
    }

    public VirtualImage(IServiceProvider serviceProvider)
        : this((serviceProvider?.GetService(typeof(IUriContext)) as IUriContext)?.BaseUri)
    {
    }

    public IImageLoaderService? Pipeline
    {
        get => GetValue(PipelineProperty);
        set => SetValue(PipelineProperty, value);
    }

    public string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public IImage? PlaceholderImage
    {
        get => GetValue(PlaceholderImageProperty);
        set => SetValue(PlaceholderImageProperty, value);
    }

    public IImage? FallbackImage
    {
        get => GetValue(FallbackImageProperty);
        set => SetValue(FallbackImageProperty, value);
    }

    public Stretch Stretch
    {
        get => GetValue(StretchProperty);
        set => SetValue(StretchProperty, value);
    }

    public StretchDirection StretchDirection
    {
        get => GetValue(StretchDirectionProperty);
        set => SetValue(StretchDirectionProperty, value);
    }

    public bool AutoDecodeSize
    {
        get => GetValue(AutoDecodeSizeProperty);
        set => SetValue(AutoDecodeSizeProperty, value);
    }

    public int? DecodeWidth
    {
        get => GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, value);
    }

    public int? DecodeHeight
    {
        get => GetValue(DecodeHeightProperty);
        set => SetValue(DecodeHeightProperty, value);
    }

    public int DecodeSizeStep
    {
        get => GetValue(DecodeSizeStepProperty);
        set => SetValue(DecodeSizeStepProperty, value);
    }

    public TimeSpan DebounceDelay
    {
        get => GetValue(DebounceDelayProperty);
        set => SetValue(DebounceDelayProperty, value);
    }

    public bool LoadOnlyWhenInViewport
    {
        get => GetValue(LoadOnlyWhenInViewportProperty);
        set => SetValue(LoadOnlyWhenInViewportProperty, value);
    }

    public double ViewportPreloadMargin
    {
        get => GetValue(ViewportPreloadMarginProperty);
        set => SetValue(ViewportPreloadMarginProperty, value);
    }

    public bool ReleaseWhenOffscreen
    {
        get => GetValue(ReleaseWhenOffscreenProperty);
        set => SetValue(ReleaseWhenOffscreenProperty, value);
    }

    public ImageLoadPriority? Priority
    {
        get => GetValue(PriorityProperty);
        set => SetValue(PriorityProperty, value);
    }

    public string? FormatHint
    {
        get => GetValue(FormatHintProperty);
        set => SetValue(FormatHintProperty, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetAndRaise(IsLoadingProperty, ref _isLoading, value);
    }

    public ImageLoadState State
    {
        get => _state;
        private set => SetAndRaise(StateProperty, ref _state, value);
    }

    public Exception? Failure
    {
        get => _failure;
        private set => SetAndRaise(FailureProperty, ref _failure, value);
    }

    public IImage? CurrentImage
    {
        get => _currentImage;
        private set => SetAndRaise(CurrentImageProperty, ref _currentImage, value);
    }

    public double? CodeWidth
    {
        get => GetValue(CodeWidthProperty);
        set => SetValue(CodeWidthProperty, value);
    }

    public double? CodeHeight
    {
        get => GetValue(CodeHeightProperty);
        set => SetValue(CodeHeightProperty, value);
    }

    internal bool HasActiveHandle => _gate.HasActiveHandle;

    /// <summary>
    /// Forces a reload of the current <see cref="Source"/> (useful for retrying after failure).
    /// </summary>
    public void Reload()
    {
        if (_disposed || !this.IsAttachedToVisualTree())
            return;

        ScheduleLoad();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        EffectiveViewportChanged -= OnEffectiveViewportChanged;
        CurrentImage = null;
        IsLoading = false;
        State = ImageLoadState.Unloaded;
        _gate.Dispose();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_disposed)
            return;

        if (change.Property == SourceProperty ||
            change.Property == PipelineProperty ||
            change.Property == DecodeWidthProperty ||
            change.Property == DecodeHeightProperty ||
            change.Property == CodeWidthProperty ||
            change.Property == CodeHeightProperty ||
            change.Property == FormatHintProperty)
        {
            ScheduleLoad();
        }
        else if (change.Property == IsVisibleProperty)
        {
            if (!IsVisible && ReleaseWhenOffscreen)
                ReleaseOffscreen();
            else if (IsVisible)
                ScheduleLoad();
        }
        else if (change.Property == BoundsProperty && AutoDecodeSize && State == ImageLoadState.Loaded)
        {
            var (targetW, targetH) = ComputeTargetDecodeSize();
            if (targetW > _activeDecodeWidth || targetH > _activeDecodeHeight)
                ScheduleLoad();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_disposed && !string.IsNullOrWhiteSpace(Source))
            ScheduleLoad();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ReleaseAll(ImageLoadState.Unloaded);
        base.OnDetachedFromVisualTree(e);
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        if (_disposed)
            return;

        _hasViewportObservation = true;
        var localRect = GetEffectiveLocalRect();
        var vp = e.EffectiveViewport;
        var hasArea = vp.Width > 0 && vp.Height > 0;

        var strictlyVisible = hasArea && vp.Intersects(localRect);
        var margin = Math.Max(0, ViewportPreloadMargin);
        var withinMargin = hasArea && vp.Inflate(margin).Intersects(localRect);

        var wasWithin = _isWithinPreloadMargin;
        _isStrictlyVisible = strictlyVisible;
        _isWithinPreloadMargin = withinMargin;

        if (!withinMargin)
        {
            if (ReleaseWhenOffscreen && (State == ImageLoadState.Loaded || State == ImageLoadState.Loading))
                ReleaseOffscreen();
            else if (LoadOnlyWhenInViewport && State == ImageLoadState.Unloaded && !string.IsNullOrWhiteSpace(Source))
                State = ImageLoadState.DeferredOffscreen;
            return;
        }

        if ((!wasWithin || State == ImageLoadState.DeferredOffscreen) &&
            this.IsAttachedToVisualTree() &&
            !string.IsNullOrWhiteSpace(Source))
        {
            ScheduleLoad();
        }
    }

    protected override void OnDetachedFromLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        if(!_disposed)
            ReleaseOffscreen();
        base.OnDetachedFromLogicalTree(e);
    }

    private void ReleaseOffscreen()
    {
        CurrentImage = null;
        _gate.CancelAndRelease();
        IsLoading = false;
        State = ImageLoadState.DeferredOffscreen;
    }

    private void ReleaseAll(ImageLoadState targetState)
    {
        CurrentImage = null;
        _gate.CancelAndRelease();
        IsLoading = false;
        Failure = null;
        State = targetState;
    }

    private async void ScheduleLoad()
    {
        if (_disposed)
            return;

        var source = Source;
        if (!this.IsAttachedToVisualTree() || !IsVisible)
        {
            ReleaseAll(ImageLoadState.Unloaded);
            return;
        }

        if (string.IsNullOrWhiteSpace(source))
        {
            ReleaseAll(ImageLoadState.Unloaded);
            return;
        }

        if (LoadOnlyWhenInViewport && _hasViewportObservation && !_isWithinPreloadMargin)
        {
            ReleaseOffscreen();
            return;
        }

        CurrentImage = null;
        Failure = null;
        var token = _gate.BeginNew();
        IsLoading = true;
        State = ImageLoadState.Loading;

        IImageHandle? handle = null;
        Exception? error = null;
        var cancelled = false;

        try
        {
            var delay = DebounceDelay;
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, token.CancellationToken);

            token.CancellationToken.ThrowIfCancellationRequested();

            if (LoadOnlyWhenInViewport && _hasViewportObservation && !_isWithinPreloadMargin)
            {
                ReleaseOffscreen();
                return;
            }

            var (decodeW, decodeH) = ComputeTargetDecodeSize();
            _activeDecodeWidth = decodeW;
            _activeDecodeHeight = decodeH;

            var priority = Priority ?? (_isStrictlyVisible ? ImageLoadPriority.High : ImageLoadPriority.Normal);
            var service = Pipeline ?? VirtualImagePipeline.Default;
            var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;

            var request = new ImageFetchRequest(
                source,
                _baseUri,
                storageProvider,
                decodeW,
                decodeH,
                priority,
                FormatHint);

            handle = await service.LoadAsync(request, token.CancellationToken);
        }
        catch (OperationCanceledException) when (token.CancellationToken.IsCancellationRequested)
        {
            cancelled = true;
        }
        catch (Exception ex)
        {
            error = ex;
            _logger?.Log(this, "VirtualImage failed loading '{0}': {1}", source, ex);
        }

        if (_disposed)
        {
            handle?.Dispose();
            return;
        }

        if (cancelled)
        {
            handle?.Dispose();
            if (_gate.TryComplete(token))
            {
                IsLoading = false;
                State = ImageLoadState.Canceled;
            }
            return;
        }

        if (!_gate.TryCommitHandle(token, handle))
            return;

        if (handle is not null)
        {
            CurrentImage = handle.Image;
            Failure = null;
            State = ImageLoadState.Loaded;
        }
        else
        {
            CurrentImage = null;
            Failure = error;
            State = ImageLoadState.Failed;
        }

        if (_gate.TryComplete(token))
            IsLoading = false;
    }

    private (int Width, int Height) ComputeTargetDecodeSize()
    {
        var layoutWidth = Bounds.Width > 0
            ? Bounds.Width
            : (double.IsNaN(Width) ? 0 : Width);

        if (CodeWidth is double cw && cw > 0)
            layoutWidth = cw;

        var layoutHeight = Bounds.Height > 0
            ? Bounds.Height
            : (double.IsNaN(Height) ? 0 : Height);

        if (CodeHeight is double ch && ch > 0)
            layoutHeight = ch;

        if (layoutWidth <= 0 && HorizontalAlignment == HorizontalAlignment.Stretch)
            layoutWidth = Bounds.Width > 0 ? Bounds.Width : 0;

        if (layoutHeight <= 0 && VerticalAlignment == VerticalAlignment.Stretch)
            layoutHeight = Bounds.Height > 0 ? Bounds.Height : 0;

        var layoutSize = new Size(layoutWidth, layoutHeight);

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

        return DecodeSizeCalculator.Compute(
            layoutSize,
            scaling,
            DecodeWidth,
            DecodeHeight,
            AutoDecodeSize,
            DecodeSizeStep);
    }

    private Rect GetEffectiveLocalRect()
    {
        var w = Bounds.Width > 0 ? Bounds.Width : (!double.IsNaN(Width) && Width > 0 ? Width : 1);
        var h = Bounds.Height > 0 ? Bounds.Height : (!double.IsNaN(Height) && Height > 0 ? Height : 1);
        return new Rect(0, 0, w, h);
    }

    private IImage? GetDisplayImage()
    {
        if (CurrentImage is not null)
            return CurrentImage;

        return State switch
        {
            ImageLoadState.Loading or ImageLoadState.DeferredOffscreen => PlaceholderImage,
            ImageLoadState.Failed or ImageLoadState.Unloaded or ImageLoadState.Canceled => FallbackImage ?? PlaceholderImage,
            _ => FallbackImage ?? PlaceholderImage
        };
    }

    public override void Render(DrawingContext context)
    {
        var display = GetDisplayImage();
        if (display is not null && Bounds.Width > 0 && Bounds.Height > 0)
        {
            var viewport = new Rect(Bounds.Size);
            var sourceSize = display.Size;

            if (sourceSize.Width > 0 && sourceSize.Height > 0)
            {
                var scale = Stretch.CalculateScaling(Bounds.Size, sourceSize, StretchDirection);
                var scaledSize = sourceSize * scale;
                var destRect = viewport.CenterRect(new Rect(scaledSize)).Intersect(viewport);
                var sourceRect = new Rect(sourceSize).CenterRect(new Rect(destRect.Size / scale));

                DrawingContext.PushedState? clip = CornerRadius != default
                    ? context.PushClip(new RoundedRect(viewport, CornerRadius))
                    : null;

                context.DrawImage(display, sourceRect, destRect);
                clip?.Dispose();
                return;
            }
        }

        base.Render(context);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var display = GetDisplayImage();
        if (display is not null)
            return Stretch.CalculateSize(availableSize, display.Size, StretchDirection);

        // Sem imagem ainda: respeita Stretch para "preencher" o espaço disponível
        if (HorizontalAlignment == HorizontalAlignment.Stretch &&
            VerticalAlignment == VerticalAlignment.Stretch &&
            !double.IsInfinity(availableSize.Width) &&
            !double.IsInfinity(availableSize.Height))
        {
            return availableSize;
        }

        return base.MeasureOverride(availableSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var display = GetDisplayImage();
        if (display is not null)
            return Stretch.CalculateSize(finalSize, display.Size, StretchDirection);

        if (HorizontalAlignment == HorizontalAlignment.Stretch &&
            VerticalAlignment == VerticalAlignment.Stretch)
        {
            return finalSize;
        }

        return base.ArrangeOverride(finalSize);
    }
}
