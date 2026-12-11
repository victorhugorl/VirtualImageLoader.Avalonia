using System;
using System.Collections.Generic;
using System.Linq;

namespace VirtualImageLoader.Avalonia.Formats;

/// <summary>
/// Thread-safe registry of extensible image format decoders ordered by priority.
/// </summary>
public sealed class ImageDecoderRegistry {
    private readonly object _gate = new();
    private readonly List<IImageFormatDecoder> _decoders = new();

    public static ImageDecoderRegistry CreateDefault() {
        var registry = new ImageDecoderRegistry();
        registry.Register(new AvaloniaRasterDecoder());
        return registry;
    }

    public void Register(IImageFormatDecoder decoder, bool replaceSameFormatId = true) {
        ArgumentNullException.ThrowIfNull(decoder);

        lock (_gate) {
            if (replaceSameFormatId) {
                _decoders.RemoveAll(d =>
                    string.Equals(d.FormatId, decoder.FormatId, StringComparison.OrdinalIgnoreCase));
            }

            _decoders.Add(decoder);
            _decoders.Sort(static (a, b) => b.Priority.CompareTo(a.Priority));
        }
    }

    public bool Unregister(string formatId) {
        if (string.IsNullOrWhiteSpace(formatId))
            return false;

        lock (_gate) {
            return _decoders.RemoveAll(d =>
                string.Equals(d.FormatId, formatId, StringComparison.OrdinalIgnoreCase)) > 0;
        }
    }

    public IImageFormatDecoder? Resolve(ImageFormatProbe probe) {
        ArgumentNullException.ThrowIfNull(probe);

        IImageFormatDecoder[] snapshot;
        lock (_gate)
            snapshot = _decoders.ToArray();

        foreach (var decoder in snapshot) {
            if (decoder.CanDecode(probe))
                return decoder;
        }

        return null;
    }

    public IReadOnlyList<IImageFormatDecoder> GetDecoders() {
        lock (_gate)
            return _decoders.ToList();
    }
}
