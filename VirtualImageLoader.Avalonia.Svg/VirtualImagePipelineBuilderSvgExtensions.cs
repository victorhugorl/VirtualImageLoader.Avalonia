using System;
using VirtualImageLoader.Avalonia.Pipeline;

namespace VirtualImageLoader.Avalonia.Svg;

/// <summary>
/// Pipeline builder extensions for enabling SVG image support.
/// </summary>
public static class VirtualImagePipelineBuilderSvgExtensions {
    public static VirtualImagePipelineBuilder UseSvg(
        this VirtualImagePipelineBuilder builder,
        int defaultDimension = 256) {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddFormatDecoder(new SvgImageFormatDecoder(defaultDimension));
    }
}
