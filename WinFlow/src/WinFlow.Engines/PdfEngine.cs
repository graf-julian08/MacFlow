using ImageMagick;
using PDFtoImage;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;

namespace WinFlow.Engines;

/// <summary>
/// PDF → images (PDFium) and PDF → text (PdfPig). Several pages become a
/// folder "Name (PNG)" with one image per page; TIFF keeps all pages in one
/// file. Results are decoded again: page count and sizes must match.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class PdfEngine : IConverter
{
    public string Name => "PDFium + PdfPig";
    public const int Dpi = 150;

    public IReadOnlyList<ConversionRoute> Routes { get; } =
    [
        new("pdf", "png", SupportStatus.Verified, "PDFium", "Rendered at 150 dpi; one image per page."),
        new("pdf", "jpg", SupportStatus.Verified, "PDFium", "Rendered at 150 dpi; one image per page."),
        new("pdf", "tiff", SupportStatus.Verified, "PDFium", "Rendered at 150 dpi; all pages in one file."),
        new("pdf", "txt", SupportStatus.Verified, "PdfPig", "Text only; scanned pages without a text layer need OCR."),
    ];

    public Task<ConversionOutput> ConvertAsync(ClassifiedFile file, ConversionRoute route, ConversionOptions options,
                                               IProgress<double>? progress, CancellationToken cancellation) => Task.Run(async () =>
    {
        var bytes = await File.ReadAllBytesAsync(file.Path, cancellation);
        var dir = ConversionCatalog.OutputDirectory(file, options);
        var name = OutputPaths.BaseName(file.Path);
        if (route.To == "txt")
        {
            var text = ExtractText(bytes);
            if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException("This PDF has no text layer (it is probably scanned). Use the OCR tool.");
            var path = await SafeOutput.PublishAsync(dir, name, "txt", (temp, ct) => File.WriteAllTextAsync(temp, text, new System.Text.UTF8Encoding(false), ct),
                (temp, _) => Task.FromResult(File.ReadAllText(temp).Length > 0 ? null : "No text was written."), cancellation);
            return new ConversionOutput([path], route.Note);
        }

        var pages = PageCount(bytes);
        if (pages == 0) throw new InvalidDataException("The PDF has no pages.");
        var ext = FormatRegistry.Require(route.To).PrimaryExtension;
        if (route.To == "tiff" || pages == 1)
        {
            var single = await SafeOutput.PublishAsync(dir, name, ext,
                (temp, ct) => { WritePages(bytes, temp, route.To, progress, ct); return Task.CompletedTask; },
                (temp, _) => Task.FromResult(VerifyImages([temp], route.To, route.To == "tiff" ? pages : 1)),
                cancellation);
            return new ConversionOutput([single], route.Note);
        }
        var folder = await SafeOutput.PublishAsync(dir, $"{name} ({route.To.ToUpperInvariant()})", "",
            (temp, ct) =>
            {
                Directory.CreateDirectory(temp);
                var digits = pages.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
                var index = 0;
                foreach (var bitmap in Render(bytes))
                {
                    using (bitmap)
                    {
                        ct.ThrowIfCancellationRequested();
                        index++;
                        var page = Path.Combine(temp, $"{name} page {index.ToString().PadLeft(Math.Max(2, digits), '0')}.{ext}");
                        Encode(bitmap, route.To, page);
                        progress?.Report(index / (double)pages);
                    }
                }
                return Task.CompletedTask;
            },
            (temp, _) => Task.FromResult(VerifyImages(Directory.GetFiles(temp).Order().ToList(), route.To, pages)),
            cancellation);
        return new ConversionOutput([folder], route.Note);
    }, cancellation);

    public static int PageCount(byte[] pdf) => Conversion.GetPageCount(pdf);

    private static IEnumerable<SKBitmap> Render(byte[] pdf) =>
        Conversion.ToImages(pdf, options: new RenderOptions(Dpi: Dpi, WithAnnotations: true, BackgroundColor: SKColors.White));

    private static void Encode(SKBitmap bitmap, string format, string path)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = format == "jpg" ? image.Encode(SKEncodedImageFormat.Jpeg, 90) : image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        data.SaveTo(stream);
    }

    private static void WritePages(byte[] pdf, string temp, string format, IProgress<double>? progress, CancellationToken ct)
    {
        if (format != "tiff")
        {
            using var first = Render(pdf).First();
            Encode(first, format, temp);
            return;
        }
        using var pages = new MagickImageCollection();
        var total = PageCount(pdf);
        foreach (var bitmap in Render(pdf))
        {
            using (bitmap)
            {
                ct.ThrowIfCancellationRequested();
                using var image = SKImage.FromBitmap(bitmap);
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                var page = new MagickImage(png.ToArray());
                page.Settings.Compression = CompressionMethod.LZW;
                page.Density = new Density(Dpi);
                pages.Add(page);
                progress?.Report(pages.Count / (double)total);
            }
        }
        // libtiff links page directories by reading back: write to the path itself.
        pages.Write(temp, MagickFormat.Tiff);
    }

    private static string? VerifyImages(IReadOnlyList<string> files, string format, int expectedPages)
    {
        try
        {
            var count = 0;
            foreach (var file in files)
            {
                using var images = new MagickImageCollection();
                images.Ping(file, new MagickReadSettings { Format = format switch { "jpg" => MagickFormat.Jpeg, "tiff" => MagickFormat.Tiff, _ => MagickFormat.Png } });
                if (images.Any(i => i.Width == 0 || i.Height == 0)) return "A page image is empty.";
                count += images.Count;
            }
            return count == expectedPages ? null : $"{count} page images instead of {expectedPages}.";
        }
        catch (MagickException e)
        {
            return "A page image could not be read back: " + e.Message;
        }
    }

    /// <summary>Text in reading order, pages separated by a form feed-free blank line.</summary>
    public static string ExtractText(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        var pages = document.GetPages().Select(p => ContentOrderTextExtractor.GetText(p).TrimEnd()).ToList();
        return string.Join("\n\n", pages).Trim() + "\n";
    }
}
