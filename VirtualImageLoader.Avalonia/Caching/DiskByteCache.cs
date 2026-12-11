using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VirtualImageLoader.Avalonia.Caching;

/// <summary>
/// Streaming disk cache with LRU size quota and max-age expiration.
/// Avoids buffering whole payloads into <see cref="MemoryStream"/> or LOH <see cref="byte"/> arrays.
/// </summary>
public sealed class DiskByteCache : IByteCache {
    private readonly string _directory;
    private readonly DiskByteCacheOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();

    public DiskByteCache(string directory)
        : this(new DiskByteCacheOptions { Directory = directory }, TimeProvider.System) {
    }

    public DiskByteCache(DiskByteCacheOptions? options = null)
        : this(options ?? new DiskByteCacheOptions(), TimeProvider.System) {
    }

    internal DiskByteCache(DiskByteCacheOptions options, TimeProvider timeProvider) {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _options.Validate();
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _directory = Path.GetFullPath(_options.Directory);
    }

    public ValueTask<Stream?> TryOpenReadAsync(string key, CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        var path = GetPath(key);

        if (!File.Exists(path))
            return ValueTask.FromResult<Stream?>(null);

        try {
            var info = new FileInfo(path);
            if (!info.Exists)
                return ValueTask.FromResult<Stream?>(null);

            if (_options.MaxAge is { } maxAge) {
                var age = _timeProvider.GetUtcNow() - new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
                if (age >= maxAge) {
                    TryDeleteFile(path);
                    return ValueTask.FromResult<Stream?>(null);
                }
            }

            try {
                File.SetLastAccessTimeUtc(path, _timeProvider.GetUtcNow().UtcDateTime);
            }
            catch {
                // Best-effort touch for LRU ordering.
            }

            Stream stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                bufferSize: 16384,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan);

            return ValueTask.FromResult<Stream?>(stream);
        }
        catch (IOException) {
            return ValueTask.FromResult<Stream?>(null);
        }
        catch (UnauthorizedAccessException) {
            return ValueTask.FromResult<Stream?>(null);
        }
    }

    public async Task<Stream> StoreAndOpenReadAsync(
        string key,
        Stream source,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();

        Directory.CreateDirectory(_directory);
        var path = GetPath(key);
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";

        try {
            await using (var writeStream = new FileStream(
                             tempPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             bufferSize: 65536,
                             options: FileOptions.Asynchronous | FileOptions.SequentialScan)) {
                await source.CopyToAsync(writeStream, 65536, cancellationToken).ConfigureAwait(false);
                await writeStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            File.SetLastWriteTimeUtc(tempPath, nowUtc);
            File.SetLastAccessTimeUtc(tempPath, nowUtc);
            File.Move(tempPath, path, overwrite: true);

            EnforceLimits(protectedPath: path);

            return new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                bufferSize: 16384,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    public Task RemoveAsync(string key, CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        TryDeleteFile(GetPath(key));
        return Task.CompletedTask;
    }

    public void Clear() {
        if (!Directory.Exists(_directory))
            return;

        lock (_gate) {
            foreach (var file in Directory.EnumerateFiles(_directory))
                TryDeleteFile(file);
        }
    }

    private void EnforceLimits(string protectedPath) {
        if (_options.MaxDiskBytes is null && _options.MaxAge is null)
            return;

        lock (_gate) {
            if (!Directory.Exists(_directory))
                return;

            var now = _timeProvider.GetUtcNow();
            var files = new List<FileInfo>();
            long totalBytes = 0;

            foreach (var filePath in Directory.EnumerateFiles(_directory)) {
                if (filePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    continue;

                var info = new FileInfo(filePath);
                if (!info.Exists)
                    continue;

                if (_options.MaxAge is { } maxAge &&
                    !string.Equals(filePath, protectedPath, StringComparison.OrdinalIgnoreCase)) {
                    var age = now - new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
                    if (age >= maxAge) {
                        TryDeleteFile(filePath);
                        continue;
                    }
                }

                totalBytes += info.Length;
                files.Add(info);
            }

            if (_options.MaxDiskBytes is not { } maxDiskBytes || totalBytes <= maxDiskBytes)
                return;

            files.Sort(static (a, b) => a.LastAccessTimeUtc.CompareTo(b.LastAccessTimeUtc));
            foreach (var file in files) {
                if (totalBytes <= maxDiskBytes)
                    break;
                if (string.Equals(file.FullName, protectedPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                var len = file.Length;
                if (TryDeleteFile(file.FullName))
                    totalBytes -= len;
            }
        }
    }

    private string GetPath(string key) {
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("Cache key cannot be empty.", nameof(key));

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Path.Combine(_directory, Convert.ToHexString(bytes) + ".img");
    }

    private static bool TryDeleteFile(string path) {
        try {
            if (File.Exists(path)) {
                File.Delete(path);
                return true;
            }
        }
        catch (IOException) {
        }
        catch (UnauthorizedAccessException) {
        }
        return false;
    }
}
