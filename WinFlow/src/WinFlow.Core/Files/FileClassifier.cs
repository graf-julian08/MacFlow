using WinFlow.Core.Formats;

namespace WinFlow.Core.Files;

/// <summary>A dropped file with the format recognised from its content.</summary>
public sealed record ClassifiedFile(string Path, FileFormat? Format, bool ExtensionMismatch)
{
    public FileFamily Family => Format?.Family ?? FileFamily.Unknown;
}

/// <summary>
/// Recognises formats from file content (magic bytes) first and only falls
/// back to the extension for text-based formats that have no signature.
/// A misnamed file ("photo.png" that is really a JPEG) is treated as JPEG.
/// </summary>
public static class FileClassifier
{
    public static ClassifiedFile Classify(string path)
    {
        if (Directory.Exists(path)) return new(path, FormatRegistry.Get("folder"), false);
        var byExtension = FormatRegistry.ByExtension(path);
        byte[] head;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            head = new byte[64];
            var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            Array.Resize(ref head, read);
        }
        catch (Exception) when (byExtension is not null)
        {
            return new(path, byExtension, false);
        }
        catch (Exception)
        {
            return new(path, null, false);
        }
        var sniffed = Sniff(head, byExtension);
        var format = sniffed ?? byExtension;
        return new(path, format, sniffed is not null && byExtension is not null && sniffed.Id != byExtension.Id);
    }

    /// <summary>Format from the first bytes, or null when there is no signature.</summary>
    public static FileFormat? Sniff(byte[] h, FileFormat? hint = null)
    {
        bool At(int offset, params byte[] sig) => h.Length >= offset + sig.Length && h.AsSpan(offset, sig.Length).SequenceEqual(sig);
        bool Ascii(int offset, string s) => At(offset, System.Text.Encoding.ASCII.GetBytes(s));
        string? Brand() => h.Length >= 12 && Ascii(4, "ftyp") ? System.Text.Encoding.ASCII.GetString(h, 8, 4) : null;

        if (At(0, 0xFF, 0xD8, 0xFF)) return FormatRegistry.Require("jpg");
        if (At(0, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)) return FormatRegistry.Require("png");
        if (Ascii(0, "GIF87a") || Ascii(0, "GIF89a")) return FormatRegistry.Require("gif");
        if (Ascii(0, "RIFF") && h.Length >= 12)
        {
            if (Ascii(8, "WEBP")) return FormatRegistry.Require("webp");
            if (Ascii(8, "WAVE")) return FormatRegistry.Require("wav");
            if (Ascii(8, "AVI ")) return FormatRegistry.Require("avi");
        }
        if (Ascii(0, "BM") && h.Length >= 14 && hint?.Id is "bmp" or null) return FormatRegistry.Require("bmp");
        if (At(0, 0x49, 0x49, 0x2A, 0x00) || At(0, 0x4D, 0x4D, 0x00, 0x2A))
            return hint?.Family == FileFamily.Image && hint.Id == "raw" ? hint : FormatRegistry.Require("tiff");
        if (At(0, 0x00, 0x00, 0x01, 0x00)) return FormatRegistry.Require("ico");
        if (Ascii(0, "icns")) return FormatRegistry.Require("icns");
        if (Ascii(0, "8BPS")) return FormatRegistry.Require("psd");
        if (At(0, 0x76, 0x2F, 0x31, 0x01)) return FormatRegistry.Require("exr");
        if (At(0, 0x00, 0x00, 0x00, 0x0C, 0x6A, 0x50, 0x20, 0x20) || At(0, 0xFF, 0x4F, 0xFF, 0x51)) return FormatRegistry.Require("jp2");
        if (At(0, 0xFF, 0x0A) || At(0, 0x00, 0x00, 0x00, 0x0C, 0x4A, 0x58, 0x4C, 0x20)) return FormatRegistry.Require("jxl");
        if (Ascii(0, "%PDF")) return FormatRegistry.Require("pdf");
        if (Brand() is { } brand)
        {
            if (brand is "heic" or "heix" or "heim" or "heis" or "hevc" or "hevx" or "mif1" or "msf1")
                return brand == "mif1" && hint?.Id == "avif" ? FormatRegistry.Require("avif") : FormatRegistry.Require("heic");
            if (brand is "avif" or "avis") return FormatRegistry.Require("avif");
            if (brand == "qt  ") return FormatRegistry.Require("mov");
            if (brand is "M4A " or "M4B " or "M4P ") return FormatRegistry.Require("m4a");
            if (brand is "M4V " or "M4VH" or "M4VP") return FormatRegistry.Require("m4v");
            if (brand.StartsWith("3g", StringComparison.Ordinal)) return FormatRegistry.Require("3gp");
            // Generic ISO media: keep a matching video/audio extension.
            return hint?.Family is FileFamily.Video or FileFamily.Audio ? hint : FormatRegistry.Require("mp4");
        }
        if (At(0, 0x1A, 0x45, 0xDF, 0xA3))
            return hint?.Id is "webm" or "mka" ? hint : FormatRegistry.Require("mkv");
        if (Ascii(0, "ID3") || (h.Length > 2 && h[0] == 0xFF && (h[1] & 0xE6) == 0xE2)) return FormatRegistry.Require("mp3");
        if (Ascii(0, "fLaC")) return FormatRegistry.Require("flac");
        if (Ascii(0, "FORM") && h.Length >= 12 && (Ascii(8, "AIFF") || Ascii(8, "AIFC"))) return FormatRegistry.Require("aiff");
        if (Ascii(0, "caff")) return FormatRegistry.Require("caf");
        if (Ascii(0, "OggS"))
        {
            var text = System.Text.Encoding.ASCII.GetString(h);
            if (text.Contains("OpusHead", StringComparison.Ordinal)) return FormatRegistry.Require("opus");
            if (text.Contains("theora", StringComparison.Ordinal)) return FormatRegistry.Require("ogv");
            return FormatRegistry.Require("ogg");
        }
        if (At(0, 0x30, 0x26, 0xB2, 0x75)) return hint?.Id is "wma" ? hint : FormatRegistry.Require("wmv");
        if (Ascii(0, "#!AMR")) return FormatRegistry.Require("amr");
        if (Ascii(0, "MAC ")) return FormatRegistry.Require("ape");
        if (Ascii(0, "FLV")) return FormatRegistry.Require("flv");
        if (At(0, 0x00, 0x00, 0x01, 0xBA) || At(0, 0x00, 0x00, 0x01, 0xB3)) return FormatRegistry.Require("mpeg");
        if (h.Length > 0 && h[0] == 0x47 && hint?.Id == "ts") return hint;
        if (At(0, 0x0B, 0x77)) return FormatRegistry.Require("ac3");
        if (At(0, 0x50, 0x4B, 0x03, 0x04) || At(0, 0x50, 0x4B, 0x05, 0x06))
        {
            // ZIP containers: Office, OpenDocument and EPUB keep their identity.
            if (hint?.Family is FileFamily.Document or FileFamily.Spreadsheet or FileFamily.Presentation or FileFamily.Ebook) return hint;
            var text = System.Text.Encoding.ASCII.GetString(h);
            if (text.Contains("mimetypeapplication/epub+zip", StringComparison.Ordinal)) return FormatRegistry.Require("epub");
            if (text.Contains("vnd.oasis.opendocument.text", StringComparison.Ordinal)) return FormatRegistry.Require("odt");
            if (text.Contains("vnd.oasis.opendocument.spreadsheet", StringComparison.Ordinal)) return FormatRegistry.Require("ods");
            if (text.Contains("vnd.oasis.opendocument.presentation", StringComparison.Ordinal)) return FormatRegistry.Require("odp");
            return FormatRegistry.Require("zip");
        }
        if (At(0, 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1))
            return hint?.Id is "doc" or "xls" or "ppt" ? hint : null;
        if (At(0, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C)) return FormatRegistry.Require("7z");
        if (Ascii(0, "Rar!")) return FormatRegistry.Require("rar");
        if (At(0, 0x1F, 0x8B)) return hint?.Id == "tgz" ? hint : FormatRegistry.Require("gz");
        if (Ascii(0, "BZh")) return hint?.Id == "tbz2" ? hint : FormatRegistry.Require("bz2");
        if (At(0, 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00)) return hint?.Id == "txz" ? hint : FormatRegistry.Require("xz");
        if (Ascii(0, "MSCF")) return FormatRegistry.Require("cab");
        if (Ascii(0, "{\\rtf")) return FormatRegistry.Require("rtf");
        if (Ascii(0, "bplist")) return FormatRegistry.Require("plist");
        return null;   // text formats (txt, md, csv, json, srt, svg, …) go by extension
    }

    public static IReadOnlyList<ClassifiedFile> ClassifyAll(IEnumerable<string> paths) => paths.Select(Classify).ToList();
}
