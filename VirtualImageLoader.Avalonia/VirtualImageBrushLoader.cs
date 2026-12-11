using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Logging;
using Avalonia.Media;
using VirtualImageLoader.Avalonia.Leases;
using VirtualImageLoader.Avalonia.Pipeline;
using VirtualImageLoader.Avalonia.Sources;

namespace VirtualImageLoader.Avalonia;

/// <summary>
/// Attached-property integration for <see cref="ImageBrush"/> with proper owner types,
/// fallback support, and automatic handle cleanup on brush garbage collection.
/// </summary>
public static class VirtualImageBrushLoader {
    private static readonly ParametrizedLogger? CurrentLogger =
        Logger.TryGet(LogEventLevel.Error, "VirtualImageLoader");

    
    private static readonly ConditionalWeakTable<ImageBrush, BrushState> States = new();

    public static readonly AttachedProperty<string?> SourceProperty =
        AvaloniaProperty.RegisterAttached<ImageBrush, string?>("Source", typeof(VirtualImageBrushLoader));

    public static readonly AttachedProperty<bool> IsLoadingProperty =
        AvaloniaProperty.RegisterAttached<ImageBrush, bool>("IsLoading", typeof(VirtualImageBrushLoader));

    public static readonly AttachedProperty<IImageBrushSource?> FallbackImageProperty =
        AvaloniaProperty.RegisterAttached<ImageBrush, IImageBrushSource?>("FallbackImage", typeof(VirtualImageBrushLoader));

    public static readonly AttachedProperty<int?> DecodeWidthProperty =
        AvaloniaProperty.RegisterAttached<ImageBrush, int?>("DecodeWidth", typeof(VirtualImageBrushLoader));

    public static readonly AttachedProperty<int?> DecodeHeightProperty =
        AvaloniaProperty.RegisterAttached<ImageBrush, int?>("DecodeHeight", typeof(VirtualImageBrushLoader));

    public static readonly AttachedProperty<IImageLoaderService?> PipelineProperty =
        AvaloniaProperty.RegisterAttached<ImageBrush, IImageLoaderService?>("Pipeline", typeof(VirtualImageBrushLoader));

    static VirtualImageBrushLoader() {
        SourceProperty.Changed.AddClassHandler<ImageBrush>(OnSourceOrConfigChanged);
        FallbackImageProperty.Changed.AddClassHandler<ImageBrush>(OnFallbackChanged);
        DecodeWidthProperty.Changed.AddClassHandler<ImageBrush>(OnSourceOrConfigChanged);
        DecodeHeightProperty.Changed.AddClassHandler<ImageBrush>(OnSourceOrConfigChanged);
        PipelineProperty.Changed.AddClassHandler<ImageBrush>(OnSourceOrConfigChanged);
    }

    public static string? GetSource(ImageBrush element) => element.GetValue(SourceProperty);
    public static void SetSource(ImageBrush element, string? value) => element.SetValue(SourceProperty, value);

    public static bool GetIsLoading(ImageBrush element) => element.GetValue(IsLoadingProperty);
    private static void SetIsLoading(ImageBrush element, bool value) => element.SetValue(IsLoadingProperty, value);

    public static IImageBrushSource? GetFallbackImage(ImageBrush element) => element.GetValue(FallbackImageProperty);
    public static void SetFallbackImage(ImageBrush element, IImageBrushSource? value) => element.SetValue(FallbackImageProperty, value);

    public static int? GetDecodeWidth(ImageBrush element) => element.GetValue(DecodeWidthProperty);
    public static void SetDecodeWidth(ImageBrush element, int? value) => element.SetValue(DecodeWidthProperty, value);

    public static int? GetDecodeHeight(ImageBrush element) => element.GetValue(DecodeHeightProperty);
    public static void SetDecodeHeight(ImageBrush element, int? value) => element.SetValue(DecodeHeightProperty, value);

    public static IImageLoaderService? GetPipeline(ImageBrush element) => element.GetValue(PipelineProperty);
    public static void SetPipeline(ImageBrush element, IImageLoaderService? value) => element.SetValue(PipelineProperty, value);

    /// <summary>
    /// Explicitly releases the current handle held for an <see cref="ImageBrush"/> without waiting for GC.
    /// </summary>
    public static void Release(ImageBrush brush) {
        ArgumentNullException.ThrowIfNull(brush);
        brush.Source = null;
        if (States.TryGetValue(brush, out var state))
            state.Gate.CancelAndRelease();
        SetIsLoading(brush, false);
    }

    private static void OnFallbackChanged(ImageBrush brush, AvaloniaPropertyChangedEventArgs args) {
        if (string.IsNullOrWhiteSpace(GetSource(brush)) ||
            (States.TryGetValue(brush, out var state) && !state.Gate.HasActiveHandle && !GetIsLoading(brush))) {
            brush.Source = args.GetNewValue<IImageBrushSource?>();
        }
    }

    private static async void OnSourceOrConfigChanged(ImageBrush brush, AvaloniaPropertyChangedEventArgs args) {
        var state = States.GetValue(brush, static _ => new BrushState());
        await LoadAsync(brush, state);
    }

    private static async Task LoadAsync(ImageBrush brush, BrushState state) {
        var source = GetSource(brush);
        brush.Source = null;
        var token = state.Gate.BeginNew();

        if (string.IsNullOrWhiteSpace(source)) {
            state.Gate.CancelAndRelease();
            brush.Source = GetFallbackImage(brush);
            SetIsLoading(brush, false);
            return;
        }

        SetIsLoading(brush, true);
        IImageHandle? handle = null;
        IImageBrushSource? brushSource = null;

        try {
            var service = GetPipeline(brush) ?? VirtualImagePipeline.Default;
            handle = await service.LoadAsync(
                new ImageFetchRequest(
                    source,
                    decodeWidth: GetDecodeWidth(brush) ?? 0,
                    decodeHeight: GetDecodeHeight(brush) ?? 0),
                token.CancellationToken);

            brushSource = handle?.Image as IImageBrushSource;
            if (handle is not null && brushSource is null) {
                handle.Dispose();
                handle = null;
            }
        }
        catch (OperationCanceledException) when (token.CancellationToken.IsCancellationRequested) {
        }
        catch (Exception ex) {
            CurrentLogger?.Log(brush, "VirtualImageBrushLoader failed: {0}", ex);
        }

        if (!state.Gate.TryCommitHandle(token, handle))
            return;

        brush.Source = brushSource ?? GetFallbackImage(brush);

        if (state.Gate.TryComplete(token))
            SetIsLoading(brush, false);
    }

    private sealed class BrushState {
        public RequestGenerationGate Gate { get; } = new();
    }
}
