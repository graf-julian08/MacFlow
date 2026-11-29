using ImageMagick;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;
using WinFlow.Core.Files;
using Xunit;

namespace WinFlow.Engines.Tests;

internal static class PdfFixtures
{
    /// <summary>A4 pages: red left half, blue right half, German text (made with PdfPig, Apache-2.0).</summary>
    public static string Create(string path, int pages, bool text = true)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddTrueTypeFont(File.ReadAllBytes(SystemFont()));
        for (var i = 1; i <= pages; i++)
        {
            var page = builder.AddPage(PageSize.A4);
            page.SetTextAndFillColor(255, 0, 0);
            page.DrawRectangle(new PdfPoint(0, 0), 297, 642, lineWidth: 0, fill: true);
            page.SetTextAndFillColor(0, 0, 255);
            page.DrawRectangle(new PdfPoint(298, 0), 297, 642, lineWidth: 0, fill: true);
            page.SetTextAndFillColor(0, 0, 0);
            if (text) page.AddText($"Seite {i} - Größe ÄÖÜ ß", 20, new PdfPoint(40, 762), font);
        }
        File.WriteAllBytes(path, builder.Build());
        return path;
    }

    /// <summary>A TrueType font with umlauts from the system (Windows or macOS).</summary>
    public static string SystemFont() => new[]
    {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"),
        @"C:\Windows\Fonts\arial.ttf",
        "/System/Library/Fonts/Supplemental/Arial.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
    }.First(File.Exists);
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public class PdfEngineTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-pdf-").FullName;
    private static readonly PdfEngine Engine = new();
    public void Dispose() => TestDirectory.Delete(dir);

    private async Task<string> Convert(string pdf, string to)
    {
        var route = Engine.Routes.Single(r => r.To == to);
        return Assert.Single((await Engine.ConvertAsync(FileClassifier.Classify(pdf), route, ConversionOptions.Default, null, default)).Files);
    }

    private static void AssertPage(IMagickImage<byte> page)
    {
        // A4 at 150 dpi
        Assert.InRange((int)page.Width, 1238, 1242);
        Assert.InRange((int)page.Height, 1752, 1756);
        using var pixels = page.GetPixels();
        var left = pixels.GetPixel(300, 1200).ToColor()!;
        var right = pixels.GetPixel(940, 1200).ToColor()!;
        var top = pixels.GetPixel(1200, 40).ToColor()!;
        Assert.True(left.R > 200 && left.B < 60, $"left {left}");
        Assert.True(right.B > 200 && right.R < 60, $"right {right}");
        Assert.True(top.R > 240 && top.G > 240 && top.B > 240, $"background {top}");
    }

    [Theory]
    [InlineData("png")] [InlineData("jpg")]
    public async Task ThreePagesBecomeAFolderOfImages(string format)
    {
        var pdf = PdfFixtures.Create(Path.Combine(dir, "Bericht Ü.pdf"), 3);
        var folder = await Convert(pdf, format);
        Assert.EndsWith($"Bericht Ü ({format.ToUpperInvariant()})", folder);
        var files = Directory.GetFiles(folder).Order().ToList();
        Assert.Equal([$"Bericht Ü page 01.{format}", $"Bericht Ü page 02.{format}", $"Bericht Ü page 03.{format}"], files.Select(Path.GetFileName));
        foreach (var file in files)
        {
            using var page = new MagickImage(file);
            AssertPage(page);
        }
    }

    [Fact]
    public async Task OnePageBecomesOneImage()
    {
        var pdf = PdfFixtures.Create(Path.Combine(dir, "single.pdf"), 1);
        var png = await Convert(pdf, "png");
        Assert.True(File.Exists(png));
        Assert.EndsWith("single.png", png);
        using var page = new MagickImage(png);
        AssertPage(page);
    }

    [Fact]
    public async Task TiffKeepsAllPages()
    {
        var pdf = PdfFixtures.Create(Path.Combine(dir, "pages.pdf"), 3);
        var tiff = await Convert(pdf, "tiff");
        using var pages = new MagickImageCollection(tiff);
        Assert.Equal(3, pages.Count);
        foreach (var page in pages) AssertPage(page);
    }

    [Fact]
    public async Task TextIsExtractedInOrderWithUmlauts()
    {
        var pdf = PdfFixtures.Create(Path.Combine(dir, "text.pdf"), 2);
        var text = File.ReadAllText(await Convert(pdf, "txt"));
        Assert.Contains("Seite 1 - Größe ÄÖÜ ß", text);
        Assert.Contains("Seite 2 - Größe ÄÖÜ ß", text);
        Assert.True(text.IndexOf("Seite 1", StringComparison.Ordinal) < text.IndexOf("Seite 2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ScannedPdfWithoutTextIsRefusedForTxt()
    {
        var pdf = PdfFixtures.Create(Path.Combine(dir, "scan.pdf"), 1, text: false);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Convert(pdf, "txt"));
        Assert.Contains("OCR", error.Message);
        Assert.Single(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task CorruptPdfFailsCleanly()
    {
        var bad = Path.Combine(dir, "broken.pdf");
        File.WriteAllText(bad, "%PDF-1.7\nnot really");
        await Assert.ThrowsAnyAsync<Exception>(() => Convert(bad, "png"));
        Assert.Single(Directory.GetFiles(dir));
    }
}
