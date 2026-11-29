using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;
using WinFlow.Core.Files;

namespace WinFlow.Engines.Tools;

/// <summary>
/// PDF tools on qpdf (Apache-2.0) and PdfPig (Apache-2.0). Every result is a
/// new file whose page count (and, where it matters, text or encryption) is
/// checked before it is published.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public static class PdfTools
{
    public static string? Qpdf => ExternalTool.Find("qpdf");
    public static bool Available => Qpdf is not null;

    private static string Tool => Qpdf ?? throw new InvalidOperationException("qpdf is not available.");

    public static int Pages(string path, string? password = null)
    {
        using var doc = PdfDocument.Open(path, new ParsingOptions { Password = password ?? "" });
        return doc.NumberOfPages;
    }

    private static string Dir(ClassifiedFile f) => Path.GetDirectoryName(Path.GetFullPath(f.Path))!;

    private static async Task RunQpdf(IEnumerable<string> args, CancellationToken ct)
    {
        var r = await ExternalTool.RunAsync(Tool, args, ct);
        // qpdf: 0 = ok, 3 = warnings (output still written and checked below).
        if (r.ExitCode is not (0 or 3)) throw new IOException("qpdf: " + (r.Error + r.Output).Trim());
    }

    private static Task<string> Publish(ClassifiedFile file, string name, Func<string, CancellationToken, Task> write, Func<string, string?> verify, CancellationToken ct) =>
        SafeOutput.PublishAsync(Dir(file), name, "pdf", write, (temp, _) => Task.FromResult(verify(temp)), ct);

    private static string? ExpectPages(string path, int expected, string? password = null)
    {
        try { return Pages(path, password) == expected ? null : $"The result has {Pages(path, password)} pages instead of {expected}."; }
        catch (Exception e) { return "The result could not be read back: " + e.Message; }
    }

    // MARK: Merge, split, pages

    public static Task<string> MergeAsync(IReadOnlyList<ClassifiedFile> files, CancellationToken ct = default)
    {
        var total = files.Sum(f => Pages(f.Path));
        var name = OutputPaths.BaseName(files[0].Path) + " (merged)";
        return Publish(files[0], name, (temp, c) => RunQpdf(["--empty", "--pages", .. files.Select(f => f.Path), "--", temp], c),
            temp => ExpectPages(temp, total), ct);
    }

    /// <summary>One PDF per page in a new folder "Name (pages)".</summary>
    public static async Task<string> SplitAsync(ClassifiedFile file, CancellationToken ct = default)
    {
        var count = Pages(file.Path);
        if (count < 2) throw new InvalidOperationException("The PDF has only one page.");
        var name = OutputPaths.BaseName(file.Path);
        return await SafeOutput.PublishAsync(Dir(file), $"{name} (pages)", "", async (temp, c) =>
        {
            Directory.CreateDirectory(temp);
            var digits = Math.Max(2, count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
            for (var page = 1; page <= count; page++)
            {
                c.ThrowIfCancellationRequested();
                var target = Path.Combine(temp, $"{name} page {page.ToString().PadLeft(digits, '0')}.pdf");
                await RunQpdf([file.Path, "--pages", ".", page.ToString(System.Globalization.CultureInfo.InvariantCulture), "--", target], c);
            }
        }, (temp, _) => Task.FromResult(Directory.GetFiles(temp).Length == count && Directory.GetFiles(temp).All(p => Pages(p) == 1) ? null : "Not every page was split off."), ct);
    }

    /// <summary>Keeps the pages of a range like "1-3,5,8-z" (qpdf syntax; z = last page).</summary>
    public static Task<string> ExtractPagesAsync(ClassifiedFile file, string range, CancellationToken ct = default)
    {
        var expected = CountRange(range, Pages(file.Path));
        return Publish(file, OutputPaths.BaseName(file.Path) + $" (pages {range})", (temp, c) => RunQpdf([file.Path, "--pages", ".", range, "--", temp], c),
            temp => ExpectPages(temp, expected), ct);
    }

    /// <summary>Pages selected by a range ("1-3,5,8-z"); throws for invalid ranges.</summary>
    public static int CountRange(string range, int pages)
    {
        var count = 0;
        foreach (var part in range.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int Parse(string s) => s.Equals("z", StringComparison.OrdinalIgnoreCase) ? pages : int.TryParse(s, out var n) && n >= 1 && n <= pages ? n : throw new ArgumentException($"\"{s}\" is not a page between 1 and {pages}.");
            var bounds = part.Split('-');
            if (bounds.Length == 1) { Parse(bounds[0]); count++; }
            else if (bounds.Length == 2) { var a = Parse(bounds[0]); var b = Parse(bounds[1]); count += Math.Abs(b - a) + 1; }
            else throw new ArgumentException($"\"{part}\" is not a page range.");
        }
        if (count == 0) throw new ArgumentException("Enter pages such as 1-3,5.");
        return count;
    }

    public static Task<string> RotatePagesAsync(ClassifiedFile file, int degrees, string range = "1-z", CancellationToken ct = default)
    {
        var pages = Pages(file.Path);
        CountRange(range, pages);
        return Publish(file, OutputPaths.BaseName(file.Path) + "-rotated", (temp, c) => RunQpdf([$"--rotate={(degrees >= 0 ? "+" : "")}{degrees}:{range}", file.Path, temp], c),
            temp => ExpectPages(temp, pages), ct);
    }

    // MARK: Compress, protect, unlock

    /// <summary>Lossless optimisation (object streams, recompressed streams). Images are not downsampled.</summary>
    public static Task<string> CompressAsync(ClassifiedFile file, CancellationToken ct = default)
    {
        var pages = Pages(file.Path);
        return Publish(file, OutputPaths.BaseName(file.Path) + "-compressed",
            (temp, c) => RunQpdf(["--object-streams=generate", "--compress-streams=y", "--recompress-flate", "--compression-level=9", "--remove-unreferenced-resources=yes", file.Path, temp], c),
            temp => ExpectPages(temp, pages), ct);
    }

    public static Task<string> ProtectAsync(ClassifiedFile file, string password, CancellationToken ct = default)
    {
        if (password.Length < 4) throw new ArgumentException("Use a password with at least 4 characters.");
        var pages = Pages(file.Path);
        return Publish(file, OutputPaths.BaseName(file.Path) + "-protected",
            // AES-256; the owner password is random so only the user password matters.
            (temp, c) => RunQpdf(["--encrypt", password, Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)), "256", "--", file.Path, temp], c),
            temp =>
            {
                try { using (PdfDocument.Open(temp)) { } return "The result opens without a password."; }
                catch (Exception) { return ExpectPages(temp, pages, password); }
            }, ct);
    }

    public static Task<string> UnlockAsync(ClassifiedFile file, string password, CancellationToken ct = default)
    {
        int pages;
        try { pages = Pages(file.Path, password); }
        catch (Exception) { throw new UnauthorizedAccessException("The password is wrong."); }
        return Publish(file, OutputPaths.BaseName(file.Path) + "-unlocked",
            (temp, c) => RunQpdf([$"--password={password}", "--decrypt", file.Path, temp], c),
            temp => ExpectPages(temp, pages), ct);
    }

    // MARK: Watermark and page numbers (overlay)

    /// <summary>Text on every page, placed by a generated overlay PDF that matches each page size.</summary>
    private static async Task<string> OverlayAsync(ClassifiedFile file, string suffix, Func<int, int, string> textFor, bool watermark, string fontPath, CancellationToken ct)
    {
        var sizes = new List<(double W, double H)>();
        using (var doc = PdfDocument.Open(file.Path))
            foreach (var page in doc.GetPages()) sizes.Add((page.Width, page.Height));
        var overlay = Path.Combine(Path.GetTempPath(), $"winflow-overlay-{Guid.NewGuid():N}.pdf");
        try
        {
            var builder = new PdfDocumentBuilder();
            var font = builder.AddTrueTypeFont(await File.ReadAllBytesAsync(fontPath, ct));
            for (var i = 0; i < sizes.Count; i++)
            {
                var (w, h) = sizes[i];
                var page = builder.AddPage(w, h);
                var text = textFor(i + 1, sizes.Count);
                if (watermark)
                {
                    var size = Math.Min(w, h) / Math.Max(6, text.Length) * 1.6;
                    page.SetTextAndFillColor(180, 180, 180);
                    var measured = page.MeasureText(text, size, PdfPoint.Origin, font);
                    var width = measured.Count > 0 ? measured[^1].BoundingBox.Right - measured[0].BoundingBox.Left : size * text.Length * 0.5;
                    page.AddText(text, size, new PdfPoint((w - width) / 2, h / 2), font);
                }
                else
                {
                    page.SetTextAndFillColor(60, 60, 60);
                    var measured = page.MeasureText(text, 10, PdfPoint.Origin, font);
                    var width = measured.Count > 0 ? measured[^1].BoundingBox.Right - measured[0].BoundingBox.Left : 30;
                    page.AddText(text, 10, new PdfPoint((w - width) / 2, 24), font);
                }
            }
            await File.WriteAllBytesAsync(overlay, builder.Build(), ct);
            var first = textFor(1, sizes.Count);
            return await Publish(file, OutputPaths.BaseName(file.Path) + "-" + suffix,
                (temp, c) => RunQpdf([file.Path, watermark ? "--overlay" : "--overlay", overlay, "--", temp], c),
                temp =>
                {
                    var problem = ExpectPages(temp, sizes.Count);
                    if (problem is not null) return problem;
                    return PdfEngine.ExtractText(File.ReadAllBytes(temp)).Contains(first, StringComparison.Ordinal) ? null : "The text did not appear on the pages.";
                }, ct);
        }
        finally
        {
            SafeOutput.TryDelete(overlay);
        }
    }

    public static Task<string> WatermarkAsync(ClassifiedFile file, string text, string fontPath, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(text) ? throw new ArgumentException("Enter the watermark text.") : OverlayAsync(file, "watermark", (_, _) => text.Trim(), true, fontPath, ct);

    public static Task<string> PageNumbersAsync(ClassifiedFile file, string fontPath, CancellationToken ct = default) =>
        OverlayAsync(file, "numbered", (page, total) => $"{page} / {total}", false, fontPath, ct);

    // MARK: Images

    /// <summary>Embedded pictures into a folder "Name (images)"; JPEGs unchanged, others as PNG.</summary>
    public static async Task<string> ExtractImagesAsync(ClassifiedFile file, CancellationToken ct = default)
    {
        var name = OutputPaths.BaseName(file.Path);
        var found = 0;
        return await SafeOutput.PublishAsync(Dir(file), $"{name} (images)", "", (temp, c) =>
        {
            Directory.CreateDirectory(temp);
            using var doc = PdfDocument.Open(file.Path);
            foreach (var page in doc.GetPages())
            {
                var index = 0;
                foreach (var image in page.GetImages())
                {
                    c.ThrowIfCancellationRequested();
                    index++;
                    var stem = $"page {page.Number} image {index}";
                    if (image.TryGetPng(out var png)) File.WriteAllBytes(Path.Combine(temp, stem + ".png"), png);
                    else if (image.RawBytes.Length > 2 && image.RawBytes[0] == 0xFF && image.RawBytes[1] == 0xD8) File.WriteAllBytes(Path.Combine(temp, stem + ".jpg"), image.RawBytes.ToArray());
                    else continue;
                    found++;
                }
            }
            if (found == 0) throw new InvalidDataException("This PDF contains no extractable pictures.");
            return Task.CompletedTask;
        }, (temp, _) => Task.FromResult(Directory.GetFiles(temp).Length == found ? null : "Not every picture was written."), ct);
    }
}
