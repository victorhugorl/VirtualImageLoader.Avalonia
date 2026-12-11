using System;
using System.Threading;
using System.Threading.Tasks;
using VirtualImageLoader.Leases;
using VirtualImageLoader.Sources;

namespace VirtualImageLoader;

/// <summary>
/// Public contract for loading and leasing decoded images.
/// </summary>
public interface IImageLoaderService : IDisposable {
    Task<IImageHandle?> LoadAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken = default);
}
