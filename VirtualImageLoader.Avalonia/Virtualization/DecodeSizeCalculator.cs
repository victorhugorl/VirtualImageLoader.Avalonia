using System;
using Avalonia;

namespace VirtualImageLoader.Avalonia.Virtualization;

/// <summary>
/// Computes quantized target decode dimensions from layout bounds and display DPI scaling
/// so virtualized thumbnails decode at minimal RAM cost without churning cache keys.
/// </summary>
public static class DecodeSizeCalculator {
    public static (int DecodeWidth, int DecodeHeight) Compute(
        Size layoutSize,
        double renderScaling,
        int? explicitDecodeWidth,
        int? explicitDecodeHeight,
        bool autoDecodeSize,
        int bucketStepPixels = 32) {
        if (explicitDecodeWidth is > 0 || explicitDecodeHeight is > 0) {
            return (
                explicitDecodeWidth is > 0 ? explicitDecodeWidth.Value : 0,
                explicitDecodeHeight is > 0 ? explicitDecodeHeight.Value : 0);
        }

        if (!autoDecodeSize)
            return (0, 0);

        var scale = double.IsFinite(renderScaling) && renderScaling > 0 ? renderScaling : 1.0;
        var step = Math.Max(1, bucketStepPixels);

        var width = Quantize(layoutSize.Width * scale, step);
        var height = Quantize(layoutSize.Height * scale, step);

        return (width, height);
    }

    private static int Quantize(double rawPixels, int step) {
        if (!double.IsFinite(rawPixels) || rawPixels <= 0)
            return 0;

        var ceiled = (int)Math.Ceiling(rawPixels);
        if (step <= 1)
            return ceiled;

        return ((ceiled + step - 1) / step) * step;
    }
}
