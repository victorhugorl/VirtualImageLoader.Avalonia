using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using VirtualImageLoader.Avalonia.Caching;
using Xunit;

namespace VirtualImageLoader.Avalonia.Tests;

public sealed class DiskByteCacheTests {
    [Fact]
    public async Task StoreAndReadReturnsSeekableStreamWithoutBufferingAllInRam() {
        var dir = Path.Combine(Path.GetTempPath(), "vil-disk-" + Guid.NewGuid().ToString("N"));
        try {
            var cache = new DiskByteCache(dir);
            await using var payload = new MemoryStream(Encoding.UTF8.GetBytes("hello-image-bytes"));

            await using var writeReadStream = await cache.StoreAndOpenReadAsync("https://cdn.test/img.webp", payload);
            Assert.True(writeReadStream.CanSeek);

            using var reader = new StreamReader(writeReadStream);
            Assert.Equal("hello-image-bytes", await reader.ReadToEndAsync());

            await using var hit = await cache.TryOpenReadAsync("https://cdn.test/img.webp");
            Assert.NotNull(hit);
            Assert.True(hit!.CanSeek);
        }
        finally {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task DiskQuotaEvictsOldestAccessedEntries() {
        var dir = Path.Combine(Path.GetTempPath(), "vil-quota-" + Guid.NewGuid().ToString("N"));
        var clock = new StubTimeProvider();
        try {
            var cache = new DiskByteCache(new DiskByteCacheOptions {
                Directory = dir,
                MaxDiskBytes = 100
            }, clock);

            await using (var s1 = new MemoryStream(new byte[60]))
            await using (var r1 = await cache.StoreAndOpenReadAsync("k1", s1)) { }

            clock.Advance(TimeSpan.FromSeconds(5));

            await using (var s2 = new MemoryStream(new byte[60]))
            await using (var r2 = await cache.StoreAndOpenReadAsync("k2", s2)) { }

            // k1 (60 bytes) + k2 (60 bytes) = 120 > 100, so k1 should have been evicted.
            await using var hit1 = await cache.TryOpenReadAsync("k1");
            await using var hit2 = await cache.TryOpenReadAsync("k2");

            Assert.Null(hit1);
            Assert.NotNull(hit2);
        }
        finally {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task ExpiredDiskEntriesAreRemovedOnRead() {
        var dir = Path.Combine(Path.GetTempPath(), "vil-age-" + Guid.NewGuid().ToString("N"));
        var clock = new StubTimeProvider();
        try {
            var cache = new DiskByteCache(new DiskByteCacheOptions {
                Directory = dir,
                MaxAge = TimeSpan.FromMinutes(10)
            }, clock);

            await using (var s = new MemoryStream(new byte[32]))
            await using (var r = await cache.StoreAndOpenReadAsync("old", s)) { }

            clock.Advance(TimeSpan.FromMinutes(11));

            await using var hit = await cache.TryOpenReadAsync("old");
            Assert.Null(hit);
        }
        finally {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}
