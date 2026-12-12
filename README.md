# VirtualImageLoader.Avalonia

**High-performance asynchronous image loading for Avalonia UI applications.**

VirtualImageLoader.Avalonia is an image loading library designed to efficiently handle images in Avalonia applications, with a strong focus on memory management, performance, and UI virtualization.

It provides asynchronous image loading, automatic downsampling, memory and disk caching, request cancellation, and support for multiple image formats.

## Features

- **Memory-efficient image decoding** – Images are decoded at their target display size, avoiding unnecessary memory allocations.
- **Bounded memory cache** – Configurable memory limits, entry limits, and expiration policies.
- **Automatic resource disposal** – Unused image resources are disposed of automatically.
- **UI virtualization support** – Designed for large lists, grids, and virtualized collections.
- **Asynchronous loading** – Image downloads and decoding run asynchronously.
- **Request cancellation** – Unnecessary downloads and decoding operations can be canceled.
- **Multiple image formats** – Supports PNG, JPEG, WebP, GIF, BMP, and ICO.
- **SVG support** – Available through an optional package.
- **Disk caching** – Optional persistent caching to reduce repeated network requests.
- **Extensible architecture** – Add custom image decoders and image source providers.

## Installation

Install the main package using the .NET CLI:

```bash
dotnet add package VirtualImageLoader.Avalonia
```

To enable SVG support, install the optional package:

```bash
dotnet add package VirtualImageLoader.Avalonia.Svg
```

## Quick Start

### 1. Use VirtualImage

The recommended way to load images is through the `VirtualImage` control.

```xml
<VirtualImage
    Width="200"
    Height="200"
    Source="https://example.com/image.webp"
    Stretch="UniformToFill"
    CornerRadius="12" />
```

The control automatically handles asynchronous loading, image decoding, caching, and resource management.

### Supported image sources

`VirtualImage` supports several image sources:

```xml
<!-- Remote image -->
<VirtualImage Source="https://example.com/image.png"
                  Width="200"
                  Height="200" />

<!-- Local file -->
<VirtualImage Source="C:\Images\photo.jpg"
                  Width="200"
                  Height="200" />

<!-- Avalonia asset -->
<VirtualImage Source="avares://MyApp/Assets/image.png"
                  Width="200"
                  Height="200" />

<!-- Data URI -->
<VirtualImage Source="data:image/svg+xml;utf8,..."
                  Width="100"
                  Height="100" />
```

## Usage

### Placeholders and Fallback Images

You can provide placeholder and fallback images to improve the user experience during loading and when errors occur.

```xml
<VirtualImage
    Width="180"
    Height="180"
    Source="{Binding ImageUrl}"
    PlaceholderImage="{StaticResource LoadingPlaceholder}"
    FallbackImage="{StaticResource ErrorImage}"/>
```

- `PlaceholderImage`: Displayed while the image is loading or deferred because it is outside the viewport.
- `FallbackImage`: Displayed when the source is empty or image loading fails.

### Reloading Images

The control exposes a `Reload()` method that allows you to retry a failed image load.

```xml
<StackPanel>
    <VirtualImage x:Name="ImageControl"
                      Width="200"
                      Height="200"
                      Source="{Binding ImageUrl}" />

    <Button Content="Reload"
            Click="OnReloadClick" />
</StackPanel>
```

```csharp
private void OnReloadClick(object? sender, RoutedEventArgs e)
{
    ImageControl.Reload();
}
```

### Using Existing Avalonia Image Controls

If you prefer to keep using Avalonia's standard `Image` control, you can use the attached properties provided by `VirtualImageLoader`.

```xml
<Image Width="120"
       Height="120"
       Stretch="UniformToFill"
       VirtualImageLoader.Source="{Binding AvatarUrl}"
       VirtualImageLoader.DecodeWidth="120"
       VirtualImageLoader.DecodeHeight="120" />
```

If `DecodeWidth` and `DecodeHeight` are not specified, the library automatically calculates the target dimensions based on the control's bounds.

You can also access `VirtualImageLoader.IsLoading` to implement custom loading indicators.

### Using ImageBrush

`VirtualImageLoader` also supports asynchronous image loading through Avalonia's `ImageBrush`.

```xml
<Border Width="300"
        Height="160"
        CornerRadius="16">
    <Border.Background>
        <ImageBrush
            Stretch="UniformToFill"
            VirtualImageBrushLoader.Source="{Binding BannerUrl}"
            VirtualImageBrushLoader.DecodeWidth="300"
            VirtualImageBrushLoader.FallbackImage="{StaticResource DefaultBanner}" />
    </Border.Background>
</Border>
```

To manually release an image associated with an `ImageBrush`:

```csharp
VirtualImageBrushLoader.Release(myImageBrush);
```

## Virtualization

VirtualImageLoader.Avalonia is designed to work with large virtualized collections, such as image galleries, product catalogs, and media libraries.

Example using a `ListBox`:

```xml
<ListBox ItemsSource="{Binding Movies}">
    <ListBox.ItemTemplate>
        <DataTemplate>
            <StackPanel Orientation="Horizontal"
                        Spacing="12"
                        Margin="8">

                <VirtualImage
                    Width="96"
                    Height="144"
                    Stretch="UniformToFill"
                    CornerRadius="8"
                    Source="{Binding CoverUrl}"
                    AutoDecodeSize="True"
                    LoadOnlyWhenInViewport="True"
                    ViewportPreloadMargin="120"
                    ReleaseWhenOffscreen="True" />

                <TextBlock Text="{Binding Title}"
                           VerticalAlignment="Center" />

            </StackPanel>
        </DataTemplate>
    </ListBox.ItemTemplate>
</ListBox>
```

### Virtualization behavior

The following properties control image loading behavior in virtualized collections:

| Property | Description |
|---|---|
| `AutoDecodeSize` | Automatically calculates the optimal decoding dimensions based on the control size and display DPI. |
| `DebounceDelay` | Delays loading to avoid unnecessary requests during rapid scrolling. |
| `LoadOnlyWhenInViewport` | Loads images only when they enter the visible viewport or preload margin. |
| `ViewportPreloadMargin` | Allows images to load before becoming visible. |
| `ReleaseWhenOffscreen` | Releases image resources when controls move outside the viewport. |

These features help reduce unnecessary network requests, decoding operations, and memory consumption.

## Configuration

VirtualImageLoader.Avalonia works out of the box with a default pipeline configuration.

The default configuration includes:

- 64 MB memory cache limit.
- Maximum of 256 cached images.
- Five-minute sliding expiration.
- PNG, JPEG, WebP, GIF, BMP, and ICO support.
- HTTP, local file, and Avalonia asset sources.

For more advanced scenarios, you can configure the image pipeline globally.

### Custom Pipeline

```csharp
using System;
using System.IO;
using VirtualImageLoader.Avalonia.Caching;
using VirtualImageLoader.Avalonia.Pipeline;
using VirtualImageLoader.Avalonia.Svg;

var cacheDirectory = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "MyApp",
    "ImageCache");

var pipeline = VirtualImagePipelineBuilder.Create()
    .UseMemoryCache(new MemoryCacheOptions
    {
        MaxMemoryBytes = 96L * 1024 * 1024,
        MaxEntries = 300,
        SlidingExpiration = TimeSpan.FromMinutes(5)
    })
    .UseDiskCache(new DiskByteCacheOptions
    {
        Directory = cacheDirectory,
        MaxDiskBytes = 500L * 1024 * 1024,
        MaxAge = TimeSpan.FromDays(7)
    })
    .UseSvg()
    .WithConcurrency(
        maxConcurrentLoads: 6,
        maxConcurrentDecodes: 4)
    .Build();

VirtualImagePipeline.SetDefault(
    pipeline,
    disposePrevious: true);
```

Register the pipeline during application initialization, before using image controls.

### Memory Cache

Memory cache settings can be customized using `MemoryCacheOptions`.

```csharp
new MemoryCacheOptions
{
    MaxMemoryBytes = 64L * 1024 * 1024,
    MaxEntries = 256,
    SlidingExpiration = TimeSpan.FromMinutes(5),
    AbsoluteExpiration = TimeSpan.FromHours(1)
};
```

You can also disable memory caching entirely:

```csharp
var pipeline = VirtualImagePipelineBuilder.Create()
    .DisableMemoryCache()
    .Build();
```

### Manually Managing Memory

The pipeline exposes methods for manually managing cached resources.

```csharp
var pipeline = (VirtualImagePipeline)VirtualImagePipeline.Default;

// Release 50% of the least recently used entries.
pipeline.TrimMemory(0.5);

// Clear all cached images.
pipeline.ClearMemory();
```

To dispose of the global pipeline when the application shuts down:

```csharp
VirtualImagePipeline.ResetDefault(disposePrevious: true);
```

## SVG Support

SVG support is provided by the optional `VirtualImageLoader.Avalonia.Svg` package.

After installing the package, register the SVG decoder in your pipeline:

```csharp
var pipeline = VirtualImagePipelineBuilder.Create()
    .UseSvg(defaultDimension: 256)
    .Build();

VirtualImagePipeline.SetDefault(pipeline);
```

The SVG decoder rasterizes vector images directly at the requested decoding dimensions.

## Image Prefetching

The `ImagePrefetcher` allows you to preload images in the background before they are requested by the UI.

This is particularly useful for galleries, carousels, and media libraries.

```csharp
using VirtualImageLoader.Avalonia.Pipeline;
using VirtualImageLoader.Avalonia.Virtualization;

var prefetcher = new ImagePrefetcher(
    VirtualImagePipeline.Default);

// Preload upcoming images.
await prefetcher.PrefetchRangeAsync(
    upcomingUrls,
    decodeWidth: 160,
    decodeHeight: 160);

// Cancel pending operations.
prefetcher.CancelAll();

// Dispose when no longer needed.
prefetcher.Dispose();
```

Prefetch operations use low priority to avoid interfering with images currently visible on the screen.

## Extensibility

VirtualImageLoader.Avalonia provides an extensible architecture that allows developers to add custom image formats and image sources.

### Custom Image Format Decoders

Implement `IImageFormatDecoder` to add support for additional image formats.

```csharp
using System.Threading.Tasks;
using VirtualImageLoader.Avalonia.Formats;

public sealed class CustomImageDecoder : IImageFormatDecoder
{
    public string FormatId => "custom-format";

    public int Priority => 250;

    public bool CanDecode(ImageFormatProbe probe)
    {
        return probe.HasExtension(".xyz")
            || probe.HasContentType("image/x-xyz")
            || probe.Header.StartsWith("XYZ1"u8);
    }

    public async Task<DecodedImageResult> DecodeAsync(
        ImageDecodeContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();

        var bitmap = await CustomParser.DecodeAsync(
            context.Stream,
            context.TargetWidth,
            context.TargetHeight,
            context.CancellationToken);

        var pixels = bitmap.PixelSize;
        var estimatedBytes = (long)pixels.Width * pixels.Height * 4L;

        return new DecodedImageResult(
            bitmap,
            pixels,
            estimatedBytes,
            FormatId);
    }
}
```

Register your decoder using the pipeline builder:

```csharp
var pipeline = VirtualImagePipelineBuilder.Create()
    .UseSvg()
    .AddFormatDecoder(new CustomImageDecoder())
    .Build();

VirtualImagePipeline.SetDefault(pipeline);
```

### Custom Image Source Providers

You can also implement `ISourceProvider` to load images from custom sources such as databases, ZIP archives, or authenticated APIs.

```csharp
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VirtualImageLoader.Avalonia.Sources;

public sealed class DatabaseSourceProvider : ISourceProvider
{
    public int Order => 10;

    public async ValueTask<ImageSourceStream?> OpenAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!request.Source.StartsWith("db://"))
            return null;

        var id = request.Source.Substring("db://".Length);

        Stream stream = await MyDatabase.OpenImageAsync(
            id,
            cancellationToken);

        return new ImageSourceStream(
            stream,
            contentType: "image/webp",
            isCacheableNetworkSource: false);
    }
}
```

Register your provider:

```csharp
var pipeline = VirtualImagePipelineBuilder.Create()
    .AddSourceProvider(new DatabaseSourceProvider())
    .Build();
```

## API Reference

### VirtualImage Properties

| Property | Type | Default | Description |
|---|---|---|---|
| `Source` | `string?` | `null` | Image source URL, file path, Avalonia asset, or data URI. |
| `Pipeline` | `IImageLoaderService?` | `null` | Custom pipeline for this control. |
| `PlaceholderImage` | `IImage?` | `null` | Image displayed while loading or deferred. |
| `FallbackImage` | `IImage?` | `null` | Image displayed when loading fails. |
| `Stretch` | `Stretch` | `Uniform` | Image stretching behavior. |
| `StretchDirection` | `StretchDirection` | `Both` | Controls image scaling direction. |
| `CornerRadius` | `CornerRadius` | `0` | Image corner radius. |
| `AutoDecodeSize` | `bool` | `true` | Automatically calculates decoding dimensions. |
| `DecodeWidth` | `int?` | `null` | Maximum decoding width. |
| `DecodeHeight` | `int?` | `null` | Maximum decoding height. |
| `DecodeSizeStep` | `int` | `32` | Rounds automatic decoding dimensions to multiples of this value. |
| `DebounceDelay` | `TimeSpan` | `35 ms` | Delay before starting image loading. |
| `LoadOnlyWhenInViewport` | `bool` | `true` | Loads images only within the viewport. |
| `ViewportPreloadMargin` | `double` | `120` | Additional viewport preload margin in DIPs. |
| `ReleaseWhenOffscreen` | `bool` | `true` | Releases image resources when outside the viewport. |
| `Priority` | `ImageLoadPriority?` | `null` | Image loading priority: Low, Normal, or High. |
| `FormatHint` | `string?` | `null` | Explicit image format hint. |
| `IsLoading` | `bool` | `false` | Indicates whether the image is currently loading. |
| `State` | `ImageLoadState` | `Unloaded` | Current image loading state. |
| `Failure` | `Exception?` | `null` | Captured exception when loading fails. |
| `CurrentImage` | `IImage?` | `null` | Currently loaded image. |

### Image Loading States

The `State` property exposes the current loading state:

| State | Description |
|---|---|
| `Unloaded` | The image has not been loaded yet. |
| `DeferredOffscreen` | Loading is deferred because the control is outside the viewport. |
| `Loading` | The image is being downloaded or decoded. |
| `Loaded` | The image has been successfully loaded. |
| `Failed` | An error occurred during loading or decoding. |
| `Canceled` | The loading operation was canceled. |

## Requirements

- .NET version compatible with the published NuGet package.
- Avalonia UI.
- `VirtualImageLoader.Avalonia.Svg` for SVG support.

## Troubleshooting

**SVG images are not loading**

Make sure the optional SVG package is installed and `.UseSvg()` is called when building the pipeline.

**Images are consuming too much memory**

Ensure `AutoDecodeSize` is enabled and that the control has defined dimensions through its layout or explicit `Width` and `Height` properties.

**The previous pipeline is not being disposed**

Use `VirtualImagePipeline.SetDefault(newPipeline, disposePrevious: true)` when replacing the global pipeline.

**Custom HTTP headers or authentication are required**

You can provide your own `HttpClient` through the pipeline builder:

```csharp
var pipeline = VirtualImagePipelineBuilder.Create()
    .UseHttpClient(myHttpClient, disposeWithPipeline: false)
    .Build();
```

## Running Tests

Run the test suite using the .NET CLI:

```bash
dotnet test
```

## License

See the [LICENSE](LICENSE) file for licensing information.

## Contributing

Contributions, bug reports, and feature requests are welcome.

Feel free to open an issue or submit a pull request.