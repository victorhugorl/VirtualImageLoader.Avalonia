using System;
using System.Threading;
using System.Threading.Tasks;
using VirtualImageLoader.Avalonia.Leases;
using VirtualImageLoader.Avalonia.Sources;

namespace VirtualImageLoader.Avalonia;

/// <summary>
/// Public contract for loading and leasing decoded images.
/// </summary>
public interface IImageLoaderService : IDisposable {
    Task<IImageHandle?> LoadAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken = default);
}
