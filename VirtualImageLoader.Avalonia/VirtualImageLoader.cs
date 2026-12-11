using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Logging;
using Avalonia.VisualTree;
using VirtualImageLoader.Avalonia.Leases;
using VirtualImageLoader.Avalonia.Pipeline;
using VirtualImageLoader.Avalonia.Sources;
using VirtualImageLoader.Avalonia.Virtualization;

namespace VirtualImageLoader.Avalonia;

/// <summary>
/// Attached-property integration for <see cref="Image"/> with lifecycle handle release and downsampling support.
/// </summary>
public static class VirtualImageLoader {
    private static readonly ParametrizedLogger? CurrentLogger =
        Logger.TryGet(LogEventLevel.Error, "VirtualImageLoader");

    private static readonly ConditionalWeakTable<Image, AttachedImageState> States = new();

    public static readonly AttachedProperty<string?> SourceProperty =
        AvaloniaProperty.RegisterAttached<Image, string?>("Source", typeof(VirtualImageLoader));

    public static readonly AttachedProperty<bool> IsLoadingProperty =
        AvaloniaProperty.RegisterAttached<Image, bool>("IsLoading", typeof(VirtualImageLoader));

    public static readonly AttachedProperty<int?> DecodeWidthProperty =
        AvaloniaProperty.RegisterAttached<Image, int?>("DecodeWidth", typeof(VirtualImageLoader));

    public static readonly AttachedProperty<int?> DecodeHeightProperty =
        AvaloniaProperty.RegisterAttached<Image, int?>("DecodeHeight", typeof(VirtualImageLoader));

    public static readonly AttachedProperty<TimeSpan> DebounceDelayProperty =
        AvaloniaProperty.RegisterAttached<Image, TimeSpan>(
            "DebounceDelay",
            typeof(VirtualImageLoader),
            defaultValue: TimeSpan.FromMilliseconds(25));

    public static readonly AttachedProperty<IImageLoaderService?> PipelineProperty =
        AvaloniaProperty.RegisterAttached<Image, IImageLoaderService?>("Pipeline", typeof(VirtualImageLoader));

    static VirtualImageLoader() {
        SourceProperty.Changed.AddClassHandler<Image>(OnSourceOrConfigChanged);
        DecodeWidthProperty.Changed.AddClassHandler<Image>(OnSourceOrConfigChanged);
        DecodeHeightProperty.Changed.AddClassHandler<Image>(OnSourceOrConfigChanged);
        PipelineProperty.Changed.AddClassHandler<Image>(OnSourceOrConfigChanged);
    }

    public static string? GetSource(Image element) => element.GetValue(SourceProperty);
    public static void SetSource(Image element, string? value) => element.SetValue(SourceProperty, value);

    public static bool GetIsLoading(Image element) => element.GetValue(IsLoadingProperty);
    private static void SetIsLoading(Image element, bool value) => element.SetValue(IsLoadingProperty, value);

    public static int? GetDecodeWidth(Image element) => element.GetValue(DecodeWidthProperty);
    public static void SetDecodeWidth(Image element, int? value) => element.SetValue(DecodeWidthProperty, value);

    public static int? GetDecodeHeight(Image element) => element.GetValue(DecodeHeightProperty);
    public static void SetDecodeHeight(Image element, int? value) => element.SetValue(DecodeHeightProperty, value);

    public static TimeSpan GetDebounceDelay(Image element) => element.GetValue(DebounceDelayProperty);
    public static void SetDebounceDelay(Image element, TimeSpan value) => element.SetValue(DebounceDelayProperty, value);

    public static IImageLoaderService? GetPipeline(Image element) => element.GetValue(PipelineProperty);
    public static void SetPipeline(Image element, IImageLoaderService? value) => element.SetValue(PipelineProperty, value);

    private static async void OnSourceOrConfigChanged(Image image, AvaloniaPropertyChangedEventArgs args) {
        var state = States.GetValue(image, static _ => new AttachedImageState());
        state.EnsureSubscribed(image);

        if (!image.IsAttachedToVisualTree()) {
            image.Source = null;
            state.Gate.CancelAndRelease();
            SetIsLoading(image, false);
            return;
        }

        await LoadAsync(image, state);
    }

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e) {
        if (sender is Image image && States.TryGetValue(image, out var state))
            _ = LoadAsync(image, state);
    }

    private static void OnDetached(object? sender, VisualTreeAttachmentEventArgs e) {
        if (sender is not Image image || !States.TryGetValue(image, out var state))
            return;

        image.Source = null;
        state.Gate.CancelAndRelease();
        SetIsLoading(image, false);
    }

    private static async Task LoadAsync(Image image, AttachedImageState state) {
        var source = GetSource(image);
        image.Source = null;
        var token = state.Gate.BeginNew();

        if (string.IsNullOrWhiteSpace(source)) {
            state.Gate.CancelAndRelease();
            SetIsLoading(image, false);
            return;
        }

        SetIsLoading(image, true);
        IImageHandle? handle = null;

        try {
            var delay = GetDebounceDelay(image);
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, token.CancellationToken);

            var topLevel = TopLevel.GetTopLevel(image);
            var (decodeW, decodeH) = DecodeSizeCalculator.Compute(
                image.Bounds.Size,
                topLevel?.RenderScaling ?? 1.0,
                GetDecodeWidth(image),
                GetDecodeHeight(image),
                autoDecodeSize: true);

            var service = GetPipeline(image) ?? VirtualImagePipeline.Default;
            handle = await service.LoadAsync(
                new ImageFetchRequest(
                    source,
                    storageProvider: topLevel?.StorageProvider,
                    decodeWidth: decodeW,
                    decodeHeight: decodeH,
                    priority: ImageLoadPriority.High),
                token.CancellationToken);
        }
        catch (OperationCanceledException) when (token.CancellationToken.IsCancellationRequested) {
        }
        catch (Exception ex) {
            CurrentLogger?.Log(image, "VirtualImageLoader failed: {0}", ex);
        }

        if (!state.Gate.TryCommitHandle(token, handle))
            return;

        image.Source = handle?.Image;

        if (state.Gate.TryComplete(token))
            SetIsLoading(image, false);
    }

    private sealed class AttachedImageState {
        private int _subscribed;
        public RequestGenerationGate Gate { get; } = new();

        public void EnsureSubscribed(Image image) {
            if (Interlocked.Exchange(ref _subscribed, 1) != 0)
                return;

            image.AttachedToVisualTree += OnAttached;
            image.DetachedFromVisualTree += OnDetached;
        }
    }
}
