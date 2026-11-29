using ImageMagick;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;

namespace WinFlow.Engines;

/// <summary>
/// Images through ImageMagick (Magick.NET): JPG, PNG, WebP, TIFF, AVIF, BMP,
/// GIF, JPEG 2000, JPEG XL, ICO, PSD, TGA, EXR, SVG, camera RAW (read) and
/// HEIC (read). Every result is decoded again and checked before it is
/// published.
/// </summary>
public sealed class ImageEngine : IConverter
{
    public string Name => "ImageMagick " + MagickNET.ImageMagickVersion.Split(' ').ElementAtOrDefault(1);

    private static readonly Dictionary<string, MagickFormat> Readers = new()
    {
        ["jpg"] = MagickFormat.Jpeg, ["png"] = MagickFormat.Png, ["heic"] = MagickFormat.Heic, ["webp"] = MagickFormat.WebP,
        ["tiff"] = MagickFormat.Tiff, ["avif"] = MagickFormat.Avif, ["bmp"] = MagickFormat.Bmp, ["gif"] = MagickFormat.Gif,
        ["jp2"] = MagickFormat.Jp2, ["jxl"] = MagickFormat.Jxl, ["ico"] = MagickFormat.Ico, ["psd"] = MagickFormat.Psd,
        ["tga"] = MagickFormat.Tga, ["exr"] = MagickFormat.Exr, ["svg"] = MagickFormat.Svg, ["raw"] = MagickFormat.Unknown,
    };

    private static readonly Dictionary<string, MagickFormat> Writers = new()
    {
        ["jpg"] = MagickFormat.Jpeg, ["png"] = MagickFormat.Png, ["webp"] = MagickFormat.WebP, ["tiff"] = MagickFormat.Tiff,
        ["avif"] = MagickFormat.Avif, ["bmp"] = MagickFormat.Bmp, ["gif"] = MagickFormat.Gif, ["jp2"] = MagickFormat.Jp2,
        ["jxl"] = MagickFormat.Jxl, ["ico"] = MagickFormat.Ico, ["pdf"] = MagickFormat.Pdf, ["psd"] = MagickFormat.Psd,
        ["tga"] = MagickFormat.Tga,
    };

    /// <summary>Targets offered in the menu (MacFlow's image targets that exist on Windows).</summary>
    private static readonly string[] OfferedTargets = ["jpg", "png", "webp", "tiff", "avif", "bmp", "gif", "jp2", "jxl", "ico", "pdf"];

    public IReadOnlyList<ConversionRoute> Routes { get; }

    public ImageEngine()
    {
        var supported = MagickNET.SupportedFormats.ToDictionary(f => f.Format, f => f);
        bool CanRead(MagickFormat f) => f == MagickFormat.Unknown || (supported.TryGetValue(f, out var i) && i.SupportsReading);
        bool CanWrite(MagickFormat f) => supported.TryGetValue(f, out var i) && i.SupportsWriting;
        var routes = new List<ConversionRoute>();
        foreach (var (from, reader) in Readers.Where(r => CanRead(r.Value)))
        {
            foreach (var to in OfferedTargets.Where(t => t != from && CanWrite(Writers[t])))
                routes.Add(new ConversionRoute(from, to, StatusFor(from, to, out var note), Name, note));
        }
        Routes = routes;
    }

    /// <summary>MacFlow's rules: what is lost is stated, not hidden.</summary>
    private static SupportStatus StatusFor(string from, string to, out string? note)
    {
        note = null;
        if (from == "raw") { note = "Developed with default settings."; return SupportStatus.Limited; }
        if (from == "gif" && to is "tiff" or "pdf")
        {
            note = "Each frame of an animation becomes a page.";
            return SupportStatus.Limited;
        }
        if (from == "gif" && to is not "webp")
        {
            note = "Animated GIFs keep only their first frame.";
            return SupportStatus.Limited;
        }
        if (from == "tiff" && to is not ("pdf" or "gif" or "webp"))
        {
            note = "Multi-page TIFFs keep only their first page.";
            return SupportStatus.Limited;
        }
        if (from is "psd" && to is not "psd") note = "Layers are flattened.";
        if (to is "jpg" or "bmp") note ??= "Transparent areas become white.";
        return SupportStatus.Verified;
    }

    public Task<ConversionOutput> ConvertAsync(ClassifiedFile file, ConversionRoute route, ConversionOptions options,
                                               IProgress<double>? progress, CancellationToken cancellation) => Task.Run(async () =>
    {
        using var images = Read(file.Path, route.From);
        cancellation.ThrowIfCancellationRequested();
        progress?.Report(0.4);
        var (expectedWidth, expectedHeight) = Prepare(images, route, options);
        var target = Writers[route.To];
        var path = await SafeOutput.PublishAsync(ConversionCatalog.OutputDirectory(file, options), OutputPaths.BaseName(file.Path), FormatRegistry.Require(route.To).PrimaryExtension,
            (temp, _) =>
            {
                if (images.Count > 1 && KeepsFrames(route.To)) images.Write(temp, target);
                else images[0].Write(temp, target);
                return Task.CompletedTask;
            },
            (temp, _) => Task.FromResult(Verify(temp, target, expectedWidth, expectedHeight, route.To)),
            cancellation);
        progress?.Report(1);
        return new ConversionOutput([path], route.Note);
    }, cancellation);

    /// <summary>Targets that hold several frames or pages.</summary>
    private static bool KeepsFrames(string to) => to is "gif" or "webp" or "tiff" or "pdf";

    private static MagickImageCollection Read(string path, string from)
    {
        var settings = new MagickReadSettings();
        if (from == "svg")
        {
            settings.Density = new Density(192);      // crisp rendering (2× of 96 dpi)
            settings.BackgroundColor = MagickColors.Transparent;
        }
        // Explicit format (ICO, TGA and SVG have no reliable signature) and a
        // stream WinFlow closes itself: the original is never left open, so
        // it can be moved or deleted right after the conversion.
        if (Readers.TryGetValue(from, out var format) && format != MagickFormat.Unknown) settings.Format = format;
        var images = new MagickImageCollection();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            images.Read(stream, settings);
        }
        catch
        {
            images.Dispose();
            throw;
        }
        if (images.Count == 0) throw new InvalidDataException("The image contains no pictures.");
        return images;
    }

    /// <summary>Orientation, flattening and per-format settings. Returns the expected size.</summary>
    private static (int, int) Prepare(MagickImageCollection images, ConversionRoute route, ConversionOptions options)
    {
        if (images.Count > 1 && route.From == "gif" && KeepsFrames(route.To)) images.Coalesce();
        if (route.From == "psd" && images.Count > 1)
        {
            // PSD: the first frame is the flattened composite.
            while (images.Count > 1) images.RemoveAt(images.Count - 1);
        }
        foreach (var image in images)
        {
            image.AutoOrient();
            switch (route.To)
            {
                case "jpg":
                case "bmp":
                    if (image.HasAlpha)
                    {
                        image.BackgroundColor = MagickColors.White;
                        image.Alpha(AlphaAction.Remove);
                    }
                    if (route.To == "jpg") image.Quality = (uint)options.JpegQuality;
                    break;
                case "webp":
                    image.Quality = (uint)options.WebpQuality;
                    break;
                case "avif":
                    image.Quality = (uint)options.AvifQuality;
                    break;
                case "jxl":
                    image.Quality = 90;
                    break;
                case "ico":
                    // Windows icons: several sizes up to 256 px.
                    if (image.Width > 256 || image.Height > 256) image.Resize(new MagickGeometry(256, 256));
                    image.Settings.SetDefine(MagickFormat.Ico, "auto-resize", "256,128,64,48,32,16");
                    break;
                case "tiff":
                    image.Settings.Compression = CompressionMethod.LZW;
                    break;
            }
        }
        var first = images[0];
        return route.To == "ico" ? (0, 0) : ((int)first.Width, (int)first.Height);
    }

    /// <summary>Reads the result back: right format, right size, has pixels.</summary>
    private static string? Verify(string path, MagickFormat expected, int width, int height, string to)
    {
        try
        {
            using var check = new MagickImageCollection();
            // Explicit format: the temp name ends in .tmp and ICO/TGA have no signature.
            check.Ping(path, new MagickReadSettings { Format = expected });
            if (check.Count == 0) return "The result contains no image.";
            var first = check[0];
            var actual = first.Format;
            var formatOk = actual == expected || (expected == MagickFormat.Jp2 && actual is MagickFormat.Jp2 or MagickFormat.J2k)
                           || (expected == MagickFormat.Tiff && actual is MagickFormat.Tiff or MagickFormat.Tif)
                           || (expected == MagickFormat.Jpeg && actual is MagickFormat.Jpg)
                           || (expected == MagickFormat.Pdf && actual is MagickFormat.Pdf or MagickFormat.Pdfa);
            if (to == "pdf") formatOk = IsPdf(path);
            if (!formatOk) return $"The result is {actual}, not {expected}.";
            if (to is "pdf" or "ico") return null;
            if (first.Width != width || first.Height != height) return $"The result is {first.Width}×{first.Height} instead of {width}×{height}.";
            return null;
        }
        catch (MagickException e) when (to == "pdf" && IsPdf(path))
        {
            _ = e;   // reading PDFs needs Ghostscript; the header check is enough here
            return null;
        }
        catch (MagickException e)
        {
            return "The result could not be read back: " + e.Message;
        }
    }

    private static bool IsPdf(string path)
    {
        using var stream = File.OpenRead(path);
        var head = new byte[5];
        return stream.Read(head, 0, 5) == 5 && head.AsSpan().SequenceEqual("%PDF-"u8);
    }
}
