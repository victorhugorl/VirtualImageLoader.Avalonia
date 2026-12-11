using System;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace VirtualImageLoader.Avalonia.Formats;

/// <summary>
/// Decodes standard raster formats supported by Avalonia/Skia (PNG, JPEG, WebP, GIF, BMP, ICO)
/// with decode-time downsampling to avoid loading full-resolution bitmaps into RAM.
/// </summary>
public sealed class AvaloniaRasterDecoder : IImageFormatDecoder {
    public string FormatId => "raster";

    public int Priority => 0;

    public bool CanDecode(ImageFormatProbe probe) {
        // Explicit SVG should not be swallowed by raster fallback if no SVG decoder is registered?
        // Reject SVG markup so missing SVG plugin fails clearly instead of throwing an opaque Skia codec error.
        if (probe.IsSvg())
            return false;

        return probe.IsWebP() ||
               probe.IsPng() ||
               probe.IsJpeg() ||
               probe.IsGif() ||
               probe.IsBmp() ||
               probe.IsIco() ||
               probe.Header.Length > 0;
    }

    public Task<DecodedImageResult> DecodeAsync(ImageDecodeContext context) {
        ArgumentNullException.ThrowIfNull(context);
        context.CancellationToken.ThrowIfCancellationRequested();

        var stream = context.Stream;
        if (stream.CanSeek)
            stream.Position = 0;

        Bitmap bitmap;
        if (context.TargetWidth > 0) {
            bitmap = Bitmap.DecodeToWidth(stream, context.TargetWidth, BitmapInterpolationMode.HighQuality);
        }
        else if (context.TargetHeight > 0) {
            bitmap = Bitmap.DecodeToHeight(stream, context.TargetHeight, BitmapInterpolationMode.HighQuality);
        }
        else {
            bitmap = new Bitmap(stream);
        }

        var pixels = bitmap.PixelSize;
        var estimatedBytes = Math.Max(1024L, (long)pixels.Width * pixels.Height * 4L);
        var detectedFormat = context.Probe.DetectKnownFormatId() ?? FormatId;

        return Task.FromResult(new DecodedImageResult(bitmap, pixels, estimatedBytes, detectedFormat));
    }
}
