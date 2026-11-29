using ImageMagick;
using OrientationType = ImageMagick.Orientation;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;

namespace WinFlow.Engines.Tools;

public enum RotateOperation { Left90, Right90, Rotate180, FlipHorizontal, FlipVertical }

/// <summary>Values of the Enhance panel; 0 means "unchanged" for every slider.</summary>
public sealed record Adjustments
{
    public double Brightness { get; init; }      // −100 … 100
    public double Contrast { get; init; }        // −100 … 100
    public double Saturation { get; init; }      // −100 … 100
    public double Sharpness { get; init; }       // 0 … 100
    public double Exposure { get; init; }        // −2 … 2 EV
    public double Temperature { get; init; }     // −100 (cool) … 100 (warm)
    public double Shadows { get; init; }         // −100 … 100 (lift)
    public double Highlights { get; init; }      // −100 … 100 (recover)
    public bool IsNeutral => this == new Adjustments();
}

/// <summary>One metadata entry as shown in the Metadata panel.</summary>
public sealed record MetadataEntry(string Group, string Key, string Label, string Value, bool Editable, bool Sensitive);

/// <summary>
/// Image tools (MacFlow's ⌘ menu for images). Every tool writes a new file
/// next to the original ("Photo-cropped.jpg"); the original is never
/// changed. Results are decoded again before they are published.
/// </summary>
public static class ImageTools
{
    /// <summary>Formats the tools can write back in the same format.</summary>
    private static readonly Dictionary<string, MagickFormat> SameFormat = new()
    {
        ["jpg"] = MagickFormat.Jpeg, ["png"] = MagickFormat.Png, ["webp"] = MagickFormat.WebP, ["tiff"] = MagickFormat.Tiff,
        ["avif"] = MagickFormat.Avif, ["bmp"] = MagickFormat.Bmp, ["gif"] = MagickFormat.Gif, ["jp2"] = MagickFormat.Jp2, ["jxl"] = MagickFormat.Jxl,
    };

    /// <summary>Output format for a source: same format when writable, otherwise PNG (HEIC, PSD, ICO, SVG …).</summary>
    public static (string Ext, MagickFormat Format) OutputFormat(ClassifiedFile file) =>
        file.Format is { } f && SameFormat.TryGetValue(f.Id, out var m) ? (f.PrimaryExtension, m) : ("png", MagickFormat.Png);

    public static MagickImage Load(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var image = new MagickImage(stream);
        return image;
    }

    /// <summary>Decoded, upright image for previews and tools.</summary>
    public static MagickImage LoadUpright(string path)
    {
        var image = Load(path);
        image.AutoOrient();
        return image;
    }

    private static async Task<string> Save(ClassifiedFile file, string suffix, Func<MagickImage> make, int? quality = null,
                                           string? extension = null, MagickFormat? format = null, CancellationToken ct = default)
    {
        var (ext, fmt) = OutputFormat(file);
        if (extension is not null) { ext = extension; fmt = format!.Value; }
        using var image = make();
        if (quality is { } q) image.Quality = (uint)q;
        var (w, h) = ((int)image.Width, (int)image.Height);
        return await SafeOutput.PublishAsync(Path.GetDirectoryName(Path.GetFullPath(file.Path))!, OutputPaths.BaseName(file.Path) + "-" + suffix, ext,
            (temp, _) => { image.Write(temp, fmt); return Task.CompletedTask; },
            (temp, _) => Task.FromResult(Verify(temp, fmt, w, h)), ct);
    }

    internal static string? Verify(string path, MagickFormat format, int width, int height)
    {
        try
        {
            using var check = new MagickImageCollection();
            check.Ping(path, new MagickReadSettings { Format = format });
            if (check.Count == 0) return "The result contains no image.";
            if (format == MagickFormat.Pdf) return null;
            var first = check[0];
            var swapped = first.Orientation is OrientationType.RightTop or OrientationType.LeftBottom or OrientationType.LeftTop or OrientationType.RightBottom;
            var (w, h) = swapped ? ((int)first.Height, (int)first.Width) : ((int)first.Width, (int)first.Height);
            return width > 0 && (w != width || h != height) ? $"The result is {w}×{h} instead of {width}×{height}." : null;
        }
        catch (MagickException e)
        {
            return "The result could not be read back: " + e.Message;
        }
    }

    // MARK: Crop

    /// <summary>Crops the upright image to the rectangle (pixels, upright coordinates).</summary>
    public static Task<string> CropAsync(ClassifiedFile file, int x, int y, int width, int height, CancellationToken ct = default) =>
        Task.Run(() => Save(file, "cropped", () =>
        {
            var image = LoadUpright(file.Path);
            if (width <= 0 || height <= 0 || x < 0 || y < 0 || x + width > image.Width || y + height > image.Height)
            {
                image.Dispose();
                throw new ArgumentOutOfRangeException(nameof(width), "The crop area lies outside the image.");
            }
            image.Crop(new MagickGeometry(x, y, (uint)width, (uint)height));
            image.ResetPage();
            return image;
        }, ct: ct), ct);

    /// <summary>Largest centred rectangle of an aspect ratio inside an image.</summary>
    public static (int X, int Y, int W, int H) CenteredAspect(int width, int height, double ratio)
    {
        var w = width;
        var h = (int)Math.Round(width / ratio);
        if (h > height) { h = height; w = (int)Math.Round(height * ratio); }
        return ((width - w) / 2, (height - h) / 2, w, h);
    }

    // MARK: Rotate

    /// <summary>
    /// JPEG and HEIC: only the EXIF orientation changes — no re-encoding, no
    /// quality loss (Windows, browsers and phones honour it). Other formats
    /// are re-encoded rotated (lossless for PNG, TIFF, BMP, GIF).
    /// </summary>
    public static Task<string> RotateAsync(ClassifiedFile file, RotateOperation operation, CancellationToken ct = default) => Task.Run(async () =>
    {
        if (file.Format?.Id == "jpg" && await RotateByOrientation(file, operation, ct) is { } lossless) return lossless;
        return await Save(file, "rotated", () =>
        {
            var image = LoadUpright(file.Path);
            switch (operation)
            {
                case RotateOperation.Left90: image.Rotate(270); break;
                case RotateOperation.Right90: image.Rotate(90); break;
                case RotateOperation.Rotate180: image.Rotate(180); break;
                case RotateOperation.FlipHorizontal: image.Flop(); break;
                case RotateOperation.FlipVertical: image.Flip(); break;
            }
            image.ResetPage();
            return image;
        }, quality: file.Format?.Id == "jpg" ? 95 : null, ct: ct);
    }, ct);

    /// <summary>
    /// Several steps (e.g. ↻ ↻ ⇋) reduced to at most a mirror plus one
    /// rotation, then applied once — JPEG stays a single lossless change.
    /// </summary>
    public static Task<string> RotateAsync(ClassifiedFile file, IReadOnlyList<RotateOperation> steps, CancellationToken ct = default)
    {
        var final = steps.Aggregate(OrientationType.TopLeft, Compose);
        var ops = final switch
        {
            OrientationType.RightTop => [RotateOperation.Right90],
            OrientationType.BottomRight => [RotateOperation.Rotate180],
            OrientationType.LeftBottom => [RotateOperation.Left90],
            OrientationType.TopRight => [RotateOperation.FlipHorizontal],
            OrientationType.BottomLeft => [RotateOperation.FlipVertical],
            OrientationType.LeftTop => [RotateOperation.FlipHorizontal, RotateOperation.Left90],
            OrientationType.RightBottom => [RotateOperation.FlipHorizontal, RotateOperation.Right90],
            _ => Array.Empty<RotateOperation>(),
        };
        if (ops.Length == 0) throw new InvalidOperationException("The steps cancel each other out — nothing to save.");
        return ops.Length == 1 ? RotateAsync(file, ops[0], ct) : RotateCombinedAsync(file, ops, final, ct);
    }

    private static Task<string> RotateCombinedAsync(ClassifiedFile file, RotateOperation[] ops, OrientationType final, CancellationToken ct) => Task.Run(async () =>
    {
        if (file.Format?.Id == "jpg")
        {
            using var image = Load(file.Path);
            var current = image.Orientation == OrientationType.Undefined ? OrientationType.TopLeft : image.Orientation;
            var target = ops.Aggregate(current, Compose);
            var bytes = await File.ReadAllBytesAsync(file.Path, ct);
            if (JpegOrientation.TryWrite(bytes, (ushort)target) is { } patched)
            {
                using var upright = LoadUpright(file.Path);
                var (w, h) = ((int)upright.Height, (int)upright.Width);
                return await SafeOutput.PublishAsync(Path.GetDirectoryName(Path.GetFullPath(file.Path))!, OutputPaths.BaseName(file.Path) + "-rotated", "jpg",
                    (temp, c) => File.WriteAllBytesAsync(temp, patched, c), (temp, _) => Task.FromResult(Verify(temp, MagickFormat.Jpeg, w, h)), ct);
            }
        }
        return await Save(file, "rotated", () =>
        {
            var image = LoadUpright(file.Path);
            foreach (var op in ops)
            {
                switch (op)
                {
                    case RotateOperation.Left90: image.Rotate(270); break;
                    case RotateOperation.Right90: image.Rotate(90); break;
                    case RotateOperation.Rotate180: image.Rotate(180); break;
                    case RotateOperation.FlipHorizontal: image.Flop(); break;
                    case RotateOperation.FlipVertical: image.Flip(); break;
                }
            }
            image.ResetPage();
            return image;
        }, quality: file.Format?.Id == "jpg" ? 95 : null, ct: ct);
    }, ct);

    /// <summary>Null when the JPEG has no EXIF orientation entry to change.</summary>
    private static async Task<string?> RotateByOrientation(ClassifiedFile file, RotateOperation operation, CancellationToken ct)
    {
        using var image = Load(file.Path);
        var current = image.Orientation == OrientationType.Undefined ? OrientationType.TopLeft : image.Orientation;
        var next = Compose(current, operation);
        var bytes = await File.ReadAllBytesAsync(file.Path, ct);
        if (JpegOrientation.TryWrite(bytes, (ushort)next) is not { } patched) return null;
        using var upright = LoadUpright(file.Path);
        var swap = operation is RotateOperation.Left90 or RotateOperation.Right90;
        var (w, h) = swap ? ((int)upright.Height, (int)upright.Width) : ((int)upright.Width, (int)upright.Height);
        return await SafeOutput.PublishAsync(Path.GetDirectoryName(Path.GetFullPath(file.Path))!, OutputPaths.BaseName(file.Path) + "-rotated", "jpg",
            (temp, c) => File.WriteAllBytesAsync(temp, patched, c),
            (temp, _) => Task.FromResult(Verify(temp, MagickFormat.Jpeg, w, h)), ct);
    }

    /// <summary>EXIF orientation after applying an operation to what the viewer sees.</summary>
    public static OrientationType Compose(OrientationType current, RotateOperation op)
    {
        // Orientation as (rotation in quarter turns clockwise, mirrored) of the displayed image.
        var (rot, mirror) = current switch
        {
            OrientationType.TopRight => (0, true), OrientationType.BottomRight => (2, false), OrientationType.BottomLeft => (2, true),
            OrientationType.LeftTop => (1, true), OrientationType.RightTop => (1, false), OrientationType.RightBottom => (3, true),
            OrientationType.LeftBottom => (3, false), _ => (0, false),
        };
        switch (op)
        {
            case RotateOperation.Right90: rot = (rot + 1) % 4; break;
            case RotateOperation.Left90: rot = (rot + 3) % 4; break;
            case RotateOperation.Rotate180: rot = (rot + 2) % 4; break;
            case RotateOperation.FlipHorizontal: mirror = !mirror; rot = (4 - rot) % 4; break;
            case RotateOperation.FlipVertical: mirror = !mirror; rot = (6 - rot) % 4; break;
        }
        return (rot, mirror) switch
        {
            (0, false) => OrientationType.TopLeft, (0, true) => OrientationType.TopRight,
            (1, false) => OrientationType.RightTop, (1, true) => OrientationType.LeftTop,
            (2, false) => OrientationType.BottomRight, (2, true) => OrientationType.BottomLeft,
            (3, false) => OrientationType.LeftBottom, _ => OrientationType.RightBottom,
        };
    }

    // MARK: Enhance

    public static MagickImage ApplyAdjustments(MagickImage image, Adjustments a)
    {
        if (a.Exposure != 0) image.Evaluate(Channels.RGB, EvaluateOperator.Multiply, Math.Pow(2, a.Exposure));
        if (a.Brightness != 0 || a.Contrast != 0) image.BrightnessContrast(new Percentage(a.Brightness * 0.6), new Percentage(a.Contrast * 0.6));
        if (a.Saturation != 0) image.Modulate(new Percentage(100), new Percentage(100 + a.Saturation), new Percentage(100));
        if (a.Temperature != 0)
        {
            // Warm: more red, less blue; cool: the opposite.
            var t = a.Temperature / 100.0 * 0.12;
            image.Evaluate(Channels.Red, EvaluateOperator.Multiply, 1 + t);
            image.Evaluate(Channels.Blue, EvaluateOperator.Multiply, 1 - t);
        }
        if (a.Shadows != 0 || a.Highlights != 0) ToneCurve(image, a.Shadows / 100.0, a.Highlights / 100.0);
        if (a.Sharpness > 0) image.UnsharpMask(1.2, 1.0, a.Sharpness / 100.0 * 1.5, 0.02);
        return image;
    }

    /// <summary>Shadows lift dark tones, highlights pull bright tones down — a smooth curve (CLUT).</summary>
    private static void ToneCurve(MagickImage image, double shadows, double highlights)
    {
        using var clut = new MagickImage(MagickColors.Black, 256, 1);
        using (var pixels = clut.GetPixels())
        {
            for (var i = 0; i < 256; i++)
            {
                var v = i / 255.0;
                var lift = shadows * 0.35 * Math.Pow(1 - v, 2) * v * 4;
                var recover = -highlights * 0.35 * Math.Pow(v, 2) * (1 - v) * 4;
                var value = (byte)Math.Clamp(Math.Round((v + lift + recover) * 255), 0, 255);
                pixels.SetPixel(i, 0, [value, value, value]);
            }
        }
        image.Clut(clut, PixelInterpolateMethod.Bilinear);
    }

    public static Task<string> AdjustAsync(ClassifiedFile file, Adjustments adjustments, CancellationToken ct = default) =>
        Task.Run(() => Save(file, "edited", () => ApplyAdjustments(LoadUpright(file.Path), adjustments), quality: 92, ct: ct), ct);

    // MARK: Compress

    /// <summary>Re-encodes at a quality; JPG/WebP/AVIF/JXL lossy, PNG with maximum lossless compression.</summary>
    public static Task<string> CompressAsync(ClassifiedFile file, int quality, CancellationToken ct = default) =>
        Task.Run(() => Save(file, "compressed", () =>
        {
            var image = LoadUpright(file.Path);
            image.Strip();
            var (ext, _) = OutputFormat(file);
            if (ext == "png") image.Settings.SetDefine(MagickFormat.Png, "compression-level", "9");
            return image;
        }, quality: quality, ct: ct), ct);

    /// <summary>
    /// Highest quality whose result fits <paramref name="maxBytes"/>; null if
    /// even the lowest allowed quality (10) is too big — the panel then says so
    /// instead of pretending.
    /// </summary>
    public static int? QualityForSize(string path, string ext, long maxBytes)
    {
        using var image = LoadUpright(path);
        image.Strip();
        var format = ext switch { "webp" => MagickFormat.WebP, "avif" => MagickFormat.Avif, "jxl" => MagickFormat.Jxl, _ => MagickFormat.Jpeg };
        int lo = 10, hi = 95;
        int? best = null;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            image.Quality = (uint)mid;
            var size = image.ToByteArray(format).LongLength;
            if (size <= maxBytes) { best = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return best;
    }

    public static long EncodedSize(string path, string ext, int quality)
    {
        using var image = LoadUpright(path);
        image.Strip();
        image.Quality = (uint)quality;
        var format = ext switch { "webp" => MagickFormat.WebP, "avif" => MagickFormat.Avif, "jxl" => MagickFormat.Jxl, "png" => MagickFormat.Png, _ => MagickFormat.Jpeg };
        return image.ToByteArray(format).LongLength;
    }

    // MARK: Resize, background, PDF

    public static Task<string> ResizeAsync(ClassifiedFile file, int width, int height, CancellationToken ct = default) =>
        Task.Run(() => Save(file, "resized", () =>
        {
            if (width < 1 || height < 1 || width > 30000 || height > 30000) throw new ArgumentOutOfRangeException(nameof(width), "Choose a size between 1 and 30000 pixels.");
            var image = LoadUpright(file.Path);
            image.FilterType = FilterType.Lanczos;
            image.Resize(new MagickGeometry((uint)width, (uint)height) { IgnoreAspectRatio = true });
            return image;
        }, ct: ct), ct);

    public static Task<string> BackgroundAsync(ClassifiedFile file, MagickColor color, CancellationToken ct = default) =>
        Task.Run(() => Save(file, "background", () =>
        {
            var image = LoadUpright(file.Path);
            image.BackgroundColor = color;
            image.Alpha(AlphaAction.Remove);
            return image;
        }, ct: ct), ct);

    /// <summary>All images, in order, as pages of one PDF next to the first image.</summary>
    public static Task<string> MakePdfAsync(IReadOnlyList<ClassifiedFile> files, CancellationToken ct = default) => Task.Run(async () =>
    {
        using var pages = new MagickImageCollection();
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            var page = LoadUpright(f.Path);
            if (page.HasAlpha) { page.BackgroundColor = MagickColors.White; page.Alpha(AlphaAction.Remove); }
            page.Density = new Density(150);
            pages.Add(page);
        }
        var first = files[0];
        var name = files.Count == 1 ? OutputPaths.BaseName(first.Path) : OutputPaths.BaseName(first.Path) + " and more";
        return await SafeOutput.PublishAsync(Path.GetDirectoryName(Path.GetFullPath(first.Path))!, name, "pdf",
            (temp, _) => { pages.Write(temp, MagickFormat.Pdf); return Task.CompletedTask; },
            (temp, _) => Task.FromResult(PdfPageCount(temp) == files.Count ? null : "Not every image became a page."), ct);
    }, ct);

    private static int PdfPageCount(string path)
    {
        using var doc = UglyToad.PdfPig.PdfDocument.Open(path);
        return doc.NumberOfPages;
    }

    // MARK: Metadata

    private static readonly HashSet<string> SensitiveTags = ["GPSLatitude", "GPSLongitude", "GPSAltitude", "GPSLatitudeRef", "GPSLongitudeRef",
        "GPSAltitudeRef", "GPSTimestamp", "GPSDateStamp", "GPSInfo", "SerialNumber", "BodySerialNumber", "LensSerialNumber", "OwnerName", "CameraOwnerName"];

    /// <summary>Editable fields shown first; every other EXIF value is listed read-only.</summary>
    public static readonly (string Key, string Label)[] EditableFields =
    [
        ("ImageDescription", "Description"), ("Artist", "Author"), ("Copyright", "Copyright"),
        ("DateTimeOriginal", "Date taken"), ("Make", "Camera make"), ("Model", "Camera model"), ("Software", "Software"),
    ];

    public static List<MetadataEntry> ReadMetadata(string path)
    {
        using var image = Load(path);
        var list = new List<MetadataEntry>
        {
            new("File", "Format", "Format", image.Format.ToString(), false, false),
            new("File", "Size", "Dimensions", $"{image.Width} × {image.Height} px", false, false),
            new("File", "ColorSpace", "Colour space", image.ColorSpace.ToString(), false, false),
        };
        var exif = image.GetExifProfile();
        var values = exif?.Values.ToDictionary(v => v.Tag.ToString(), v => v) ?? [];
        foreach (var (key, label) in EditableFields)
            list.Add(new("EXIF", key, label, values.TryGetValue(key, out var v) ? Text(v) : "", true, false));
        foreach (var (key, value) in values.Where(kv => !EditableFields.Any(f => f.Key == kv.Key)).OrderBy(kv => kv.Key))
            list.Add(new(key.StartsWith("GPS", StringComparison.Ordinal) ? "Location" : "EXIF", key, key, Text(value), false, SensitiveTags.Contains(key)));
        if (image.GetXmpProfile() is { } xmp) list.Add(new("XMP", "XMP", "XMP packet", $"{xmp.ToByteArray().Length} bytes", false, true));
        if (image.GetIptcProfile() is { } iptc)
            foreach (var value in iptc.Values) list.Add(new("IPTC", value.Tag.ToString(), value.Tag.ToString(), value.Value, false, false));
        return list;
    }

    private static string Text(IExifValue value) => value.GetValue() switch
    {
        null => "",
        string s => s.TrimEnd('\0'),
        Rational[] r => string.Join(", ", r.Select(x => x.ToDouble().ToString("0.######", System.Globalization.CultureInfo.InvariantCulture))),
        Rational r => r.ToDouble().ToString("0.######", System.Globalization.CultureInfo.InvariantCulture),
        byte[] b => $"{b.Length} bytes",
        Array a => string.Join(", ", a.Cast<object>()),
        var o => Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>
    /// Writes a copy with edited/removed metadata. <paramref name="edits"/>:
    /// key → new value (empty = remove). Pixels are re-encoded only for
    /// formats where metadata cannot be swapped without it (lossless formats
    /// stay lossless; JPEG is written at quality 95).
    /// </summary>
    public static Task<string> WriteMetadataAsync(ClassifiedFile file, IReadOnlyDictionary<string, string> edits, bool removeLocation, bool removeAll,
                                                  CancellationToken ct = default) =>
        Task.Run(() => Save(file, removeAll ? "clean" : "metadata", () =>
        {
            var image = Load(file.Path);
            if (removeAll)
            {
                var orientation = image.Orientation;
                image.Strip();
                if (orientation is not (OrientationType.Undefined or OrientationType.TopLeft)) image.AutoOrient();
                return image;
            }
            var exif = image.GetExifProfile() ?? new ExifProfile();
            foreach (var (key, value) in edits)
            {
                var tag = typeof(ExifTag).GetProperty(key)?.GetValue(null);
                if (tag is null) continue;
                if (string.IsNullOrWhiteSpace(value)) exif.RemoveValue((ExifTag)tag);
                else if (tag is ExifTag<string> text) exif.SetValue(text, value);
            }
            if (removeLocation)
            {
                foreach (var gps in exif.Values.Where(v => v.Tag.ToString().StartsWith("GPS", StringComparison.Ordinal)).Select(v => v.Tag).ToList())
                    exif.RemoveValue(gps);
                image.RemoveProfile("xmp");       // XMP often repeats the location
            }
            image.SetProfile(exif);
            return image;
        }, quality: file.Format?.Id == "jpg" ? 95 : null, ct: ct), ct);
}

/// <summary>Changes only the EXIF orientation value inside a JPEG (no re-encoding).</summary>
internal static class JpegOrientation
{
    public static byte[]? TryWrite(byte[] jpeg, ushort orientation)
    {
        var data = (byte[])jpeg.Clone();
        var i = 2;
        while (i + 4 < data.Length && data[i] == 0xFF)
        {
            var marker = data[i + 1];
            var length = (data[i + 2] << 8) | data[i + 3];
            if (marker == 0xE1 && i + 10 < data.Length && data[i + 4] == 'E' && data[i + 5] == 'x' && data[i + 6] == 'i' && data[i + 7] == 'f')
            {
                var tiff = i + 10;
                var little = data[tiff] == 'I';
                ushort U16(int p) => little ? (ushort)(data[p] | data[p + 1] << 8) : (ushort)(data[p] << 8 | data[p + 1]);
                uint U32(int p) => little ? (uint)(data[p] | data[p + 1] << 8 | data[p + 2] << 16 | data[p + 3] << 24) : (uint)(data[p] << 24 | data[p + 1] << 16 | data[p + 2] << 8 | data[p + 3]);
                var ifd = tiff + (int)U32(tiff + 4);
                var count = U16(ifd);
                for (var e = 0; e < count; e++)
                {
                    var entry = ifd + 2 + e * 12;
                    if (U16(entry) == 0x0112)
                    {
                        if (little) { data[entry + 8] = (byte)orientation; data[entry + 9] = 0; }
                        else { data[entry + 8] = 0; data[entry + 9] = (byte)orientation; }
                        return data;
                    }
                }
                break;
            }
            if (marker == 0xDA) break;
            i += 2 + length;
        }
        return null;   // no orientation entry: the caller re-encodes instead
    }
}
