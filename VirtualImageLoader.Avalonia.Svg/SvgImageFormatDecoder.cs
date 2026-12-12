using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using Svg.Skia;
using VirtualImageLoader.Avalonia.Formats;

namespace VirtualImageLoader.Avalonia.Svg;

/// <summary>
/// Extensible <see cref="IImageFormatDecoder"/> for SVG vector graphics powered by Svg.Skia.
/// Rasterizes vectors at the exact virtualization target dimensions into a deterministically disposable <see cref="WriteableBitmap"/>.
/// </summary>
public sealed class SvgImageFormatDecoder : IImageFormatDecoder
{
    private readonly int _defaultDimension;

    public SvgImageFormatDecoder(int defaultDimension = 256)
    {
        if (defaultDimension <= 0)
            throw new ArgumentOutOfRangeException(nameof(defaultDimension));
        _defaultDimension = defaultDimension;
    }

    public string FormatId => "svg";

    public int Priority => 200;

    public bool CanDecode(ImageFormatProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        return probe.IsSvg();
    }

    public Task<DecodedImageResult> DecodeAsync(ImageDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.CancellationToken.ThrowIfCancellationRequested();

        if (context.Stream.CanSeek)
            context.Stream.Position = 0;

        using var svg = new SKSvg();
        var picture = svg.Load(context.Stream);
        if (picture is null)
            throw new InvalidOperationException("Failed to parse SVG document.");

        context.CancellationToken.ThrowIfCancellationRequested();

        var cullRect = picture.CullRect;
        var intrinsicWidth = cullRect.Width > 0 ? cullRect.Width : _defaultDimension;
        var intrinsicHeight = cullRect.Height > 0 ? cullRect.Height : _defaultDimension;

        var (targetWidth, targetHeight) = ComputeTargetPixels(
            intrinsicWidth,
            intrinsicHeight,
            context.TargetWidth,
            context.TargetHeight);

        var info = new SKImageInfo(targetWidth, targetHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        if (surface is null)
            throw new InvalidOperationException("Unable to allocate Skia surface for SVG rasterization.");

        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        var scaleX = targetWidth / intrinsicWidth;
        var scaleY = targetHeight / intrinsicHeight;
        canvas.Translate(-cullRect.Left * scaleX, -cullRect.Top * scaleY);
        canvas.Scale(scaleX, scaleY);
        canvas.DrawPicture(picture, new SKPaint { BlendMode = SKBlendMode.SrcOver });
        canvas.Flush();

        using var skImage = surface.Snapshot();
        var writeable = new WriteableBitmap(
            new PixelSize(targetWidth, targetHeight),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Unpremul);

        try
        {
            using (var fb = writeable.Lock())
            {
                var dstInfo = new SKImageInfo(
                    fb.Size.Width,
                    fb.Size.Height,
                    SKColorType.Bgra8888,
                    SKAlphaType.Unpremul);

                if (!skImage.ReadPixels(dstInfo, fb.Address, fb.RowBytes, 0, 0))
                    throw new InvalidOperationException("Failed to copy rasterized SVG pixels.");
            }
        }
        catch
        {
            writeable.Dispose();
            throw;
        }

        var estimatedBytes = Math.Max(1024L, (long)targetWidth * targetHeight * 4L);
        return Task.FromResult(new DecodedImageResult(
            writeable,
            new PixelSize(targetWidth, targetHeight),
            estimatedBytes,
            FormatId));
    }

    private static (int Width, int Height) ComputeTargetPixels(
        float intrinsicWidth,
        float intrinsicHeight,
        int targetWidth,
        int targetHeight)
    {
        var aspect = intrinsicWidth / Math.Max(1f, intrinsicHeight);

        int w;
        int h;
        if (targetWidth > 0 && targetHeight > 0)
        {
            var fitByWidthH = targetWidth / aspect;
            if (fitByWidthH <= targetHeight)
            {
                w = targetWidth;
                h = Math.Max(1, (int)Math.Round(fitByWidthH));
            }
            else
            {
                h = targetHeight;
                w = Math.Max(1, (int)Math.Round(targetHeight * aspect));
            }
        }
        else if (targetWidth > 0)
        {
            w = targetWidth;
            h = Math.Max(1, (int)Math.Round(targetWidth / aspect));
        }
        else if (targetHeight > 0)
        {
            h = targetHeight;
            w = Math.Max(1, (int)Math.Round(targetHeight * aspect));
        }
        else
        {
            w = Math.Max(1, (int)Math.Ceiling(intrinsicWidth));
            h = Math.Max(1, (int)Math.Ceiling(intrinsicHeight));
        }

        return (Math.Clamp(w, 1, 8192), Math.Clamp(h, 1, 8192));
    }
}
