using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using SkiaSharp;
using VirtualImageLoader.Avalonia.Formats;
using VirtualImageLoader.Avalonia.Pipeline;
using VirtualImageLoader.Avalonia.Sources;
using VirtualImageLoader.Avalonia.Svg;
using Xunit;

namespace VirtualImageLoader.Avalonia.Tests;

public sealed class ImageFormatAndSvgTests {
    public ImageFormatAndSvgTests() {
        TestSetup.EnsureStarted();
    }

    [Fact]
    public void FormatProbeSniffsWebPAndSvgAndPngFromMagicBytes() {
        var webpHeader = "RIFF\x24\x00\x00\x00WEBPVP8 "u8.ToArray();
        var webpProbe = new ImageFormatProbe("https://cdn.test/avatar", webpHeader);
        Assert.True(webpProbe.IsWebP());
        Assert.Equal("webp", webpProbe.DetectKnownFormatId());

        var svgBytes = Encoding.UTF8.GetBytes("  \n<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\"></svg>");
        var svgProbe = new ImageFormatProbe("https://cdn.test/icon", svgBytes);
        Assert.True(svgProbe.IsSvg());
        Assert.Equal("svg", svgProbe.DetectKnownFormatId());

        var pngHeader = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var pngProbe = new ImageFormatProbe("https://cdn.test/photo", pngHeader);
        Assert.True(pngProbe.IsPng());
        Assert.Equal("png", pngProbe.DetectKnownFormatId());
    }

    [Fact]
    public async Task WebPDecodesAndDownsamplesToReduceRamCost() {
        var largeWebP = TestImageFactory.CreateEncodedImage(800, 600, SKEncodedImageFormat.Webp, 85);

        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.Bytes(largeWebP, "image/webp"))));

        using var pipeline = VirtualImagePipelineBuilder.Create()
            .UseHttpClient(httpClient)
            .Build();

        using var fullHandle = await pipeline.LoadAsync(new ImageFetchRequest("https://cdn.test/photo.webp"));
        using var thumbHandle = await pipeline.LoadAsync(
            new ImageFetchRequest("https://cdn.test/photo.webp", decodeWidth: 100));

        Assert.NotNull(fullHandle);
        Assert.NotNull(thumbHandle);
        Assert.Equal("webp", thumbHandle!.FormatId);
        Assert.Equal(800, fullHandle!.PixelSize.Width);
        Assert.Equal(100, thumbHandle.PixelSize.Width);
        Assert.True(thumbHandle.EstimatedBytes < fullHandle.EstimatedBytes / 20);
        Assert.NotSame(fullHandle.Image, thumbHandle.Image);
    }

    [Fact]
    public async Task SvgPluginDecodesAtTargetResolutionAndDisposesCleanly() {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="50" viewBox="0 0 100 50">
              <rect width="100" height="50" fill="#336699" />
              <circle cx="50" cy="25" r="20" fill="#ffcc00" />
            </svg>
            """;
        var svgBytes = Encoding.UTF8.GetBytes(svg);

        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.Bytes(svgBytes, "image/svg+xml"))));

        using var pipeline = VirtualImagePipelineBuilder.Create()
            .UseHttpClient(httpClient)
            .UseSvg()
            .Build();

        using var handle = await pipeline.LoadAsync(
            new ImageFetchRequest("https://cdn.test/logo", decodeWidth: 200, decodeHeight: 200));

        Assert.NotNull(handle);
        Assert.Equal("svg", handle!.FormatId);
        Assert.Equal(new PixelSize(200, 100), handle.PixelSize);
        Assert.Equal(200L * 100L * 4L, handle.EstimatedBytes);
    }

    [Fact]
    public async Task DataUriSupportsInlineSvg() {
        const string svg = "<svg xmlns='http://www.w3.org/2000/svg' width='64' height='64'><rect width='64' height='64' fill='red'/></svg>";
        var dataUri = "data:image/svg+xml;utf8," + Uri.EscapeDataString(svg);

        using var pipeline = VirtualImagePipelineBuilder.Create()
            .UseSvg()
            .Build();

        using var handle = await pipeline.LoadAsync(new ImageFetchRequest(dataUri, decodeWidth: 64, decodeHeight: 64));

        Assert.NotNull(handle);
        Assert.Equal("svg", handle!.FormatId);
        Assert.Equal(new PixelSize(64, 64), handle.PixelSize);
    }

    [Fact]
    public async Task CustomFormatDecoderCanBeRegisteredAndSelectedByPriority() {
        var customBytes = Encoding.UTF8.GetBytes("MYFMT-DATA");
        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.Bytes(customBytes, "application/octet-stream"))));

        var customImg = new TrackingDisposableImage(42, 24);
        using var pipeline = VirtualImagePipelineBuilder.Create()
            .UseHttpClient(httpClient)
            .AddFormatDecoder(new CustomFormatDecoder(customImg))
            .Build();

        var handle = await pipeline.LoadAsync(new ImageFetchRequest("https://cdn.test/custom.myfmt"));
        Assert.NotNull(handle);
        Assert.Equal("myfmt", handle!.FormatId);
        Assert.Same(customImg, handle.Image);

        handle.Dispose();
        pipeline.ClearMemory();
        Assert.True(customImg.IsDisposed);
    }

    private sealed class CustomFormatDecoder : IImageFormatDecoder {
        private readonly TrackingDisposableImage _img;

        public CustomFormatDecoder(TrackingDisposableImage img) {
            _img = img;
        }

        public string FormatId => "myfmt";
        public int Priority => 300;

        public bool CanDecode(ImageFormatProbe probe) {
            return probe.Header.StartsWith("MYFMT"u8) || probe.HasExtension(".myfmt");
        }

        public Task<DecodedImageResult> DecodeAsync(ImageDecodeContext context) {
            return Task.FromResult(new DecodedImageResult(_img, new PixelSize(42, 24), 4032, FormatId));
        }
    }
}
