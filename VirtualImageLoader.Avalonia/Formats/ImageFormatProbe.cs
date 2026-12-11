using System;
using System.Text;

namespace VirtualImageLoader.Avalonia.Formats;

/// <summary>
/// Carries header bytes, MIME content type, and extension metadata for format detection.
/// </summary>
public sealed class ImageFormatProbe {
    private readonly ReadOnlyMemory<byte> _header;

    public ImageFormatProbe(
        string source,
        ReadOnlyMemory<byte> header,
        string? contentType = null,
        string? fileExtension = null,
        string? formatHint = null) {
        Source = source ?? string.Empty;
        _header = header;
        ContentType = contentType;
        FileExtension = fileExtension;
        FormatHint = formatHint;
    }

    public string Source { get; }

    public ReadOnlySpan<byte> Header => _header.Span;

    public string? ContentType { get; }

    public string? FileExtension { get; }

    public string? FormatHint { get; }

    public bool HasExtension(string extensionWithDot) {
        if (string.Equals(FileExtension, extensionWithDot, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrWhiteSpace(FormatHint) &&
            string.Equals(FormatHint, extensionWithDot, StringComparison.OrdinalIgnoreCase)) {
            return true;
        }

        return false;
    }

    public bool HasContentType(string mediaType) {
        if (string.Equals(ContentType, mediaType, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrWhiteSpace(FormatHint) &&
            string.Equals(FormatHint, mediaType, StringComparison.OrdinalIgnoreCase)) {
            return true;
        }

        return false;
    }

    public bool IsWebP() {
        if (HasContentType("image/webp") || HasExtension(".webp"))
            return true;

        var h = Header;
        return h.Length >= 12 &&
               h[0] == (byte)'R' && h[1] == (byte)'I' && h[2] == (byte)'F' && h[3] == (byte)'F' &&
               h[8] == (byte)'W' && h[9] == (byte)'E' && h[10] == (byte)'B' && h[11] == (byte)'P';
    }

    public bool IsPng() {
        if (HasContentType("image/png") || HasExtension(".png"))
            return true;

        var h = Header;
        return h.Length >= 8 &&
               h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47 &&
               h[4] == 0x0D && h[5] == 0x0A && h[6] == 0x1A && h[7] == 0x0A;
    }

    public bool IsJpeg() {
        if (HasContentType("image/jpeg") || HasExtension(".jpg") || HasExtension(".jpeg"))
            return true;

        var h = Header;
        return h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF;
    }

    public bool IsGif() {
        if (HasContentType("image/gif") || HasExtension(".gif"))
            return true;

        var h = Header;
        return h.Length >= 6 &&
               h[0] == (byte)'G' && h[1] == (byte)'I' && h[2] == (byte)'F' && h[3] == (byte)'8' &&
               (h[4] == (byte)'7' || h[4] == (byte)'9') && h[5] == (byte)'a';
    }

    public bool IsBmp() {
        if (HasContentType("image/bmp") || HasExtension(".bmp"))
            return true;

        var h = Header;
        return h.Length >= 2 && h[0] == (byte)'B' && h[1] == (byte)'M';
    }

    public bool IsIco() {
        if (HasContentType("image/x-icon") || HasContentType("image/vnd.microsoft.icon") || HasExtension(".ico"))
            return true;

        var h = Header;
        return h.Length >= 4 && h[0] == 0x00 && h[1] == 0x00 && (h[2] == 0x01 || h[2] == 0x02) && h[3] == 0x00;
    }

    public bool IsSvg() {
        if (HasContentType("image/svg+xml") || HasExtension(".svg"))
            return true;

        var h = Header;
        if (h.Length < 4)
            return false;

        // Skip UTF-8 BOM if present.
        var offset = 0;
        if (h.Length >= 3 && h[0] == 0xEF && h[1] == 0xBB && h[2] == 0xBF)
            offset = 3;

        while (offset < h.Length && (h[offset] == (byte)' ' || h[offset] == (byte)'\t' ||
                                     h[offset] == (byte)'\r' || h[offset] == (byte)'\n')) {
            offset++;
        }

        if (offset >= h.Length || h[offset] != (byte)'<')
            return false;

        var preview = Encoding.UTF8.GetString(h.Slice(offset));
        return preview.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) ||
               (preview.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) &&
                preview.Contains("<svg", StringComparison.OrdinalIgnoreCase)) ||
               (preview.StartsWith("<!DOCTYPE svg", StringComparison.OrdinalIgnoreCase));
    }

    public string? DetectKnownFormatId() {
        if (IsWebP()) return "webp";
        if (IsPng()) return "png";
        if (IsJpeg()) return "jpeg";
        if (IsGif()) return "gif";
        if (IsBmp()) return "bmp";
        if (IsIco()) return "ico";
        if (IsSvg()) return "svg";
        return null;
    }
}
