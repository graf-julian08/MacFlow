using System.IO.Compression;
using UglyToad.PdfPig;
using WinFlow.Core.Files;
using WinFlow.Engines.Tools;
using Xunit;

namespace WinFlow.Engines.Tests;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public class PdfToolsTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-pdftools-").FullName;
    public void Dispose() => TestDirectory.Delete(dir);

    /// <summary>qpdf is bundled with WinFlow and installed on CI; locally the tests are skipped when it is missing.</summary>
    private static bool Ready()
    {
        if (PdfTools.Available) return true;
        Assert.True(Environment.GetEnvironmentVariable("CI") is null, "qpdf must be installed on CI");
        return false;
    }

    private ClassifiedFile Pdf(string name, int pages) => FileClassifier.Classify(PdfFixtures.Create(Path.Combine(dir, name), pages));

    [Fact]
    public async Task MergeSplitAndExtractPages()
    {
        if (!Ready()) return;
        var a = Pdf("a.pdf", 2);
        var b = Pdf("b.pdf", 3);
        var merged = await PdfTools.MergeAsync([a, b]);
        Assert.Equal(5, PdfTools.Pages(merged));
        var text = PdfEngine.ExtractText(File.ReadAllBytes(merged));
        Assert.True(text.IndexOf("Seite 2", StringComparison.Ordinal) < text.LastIndexOf("Seite 1", StringComparison.Ordinal), "b follows a");
        var folder = await PdfTools.SplitAsync(FileClassifier.Classify(merged));
        Assert.Equal(5, Directory.GetFiles(folder).Length);
        Assert.All(Directory.GetFiles(folder), p => Assert.Equal(1, PdfTools.Pages(p)));
        var picked = await PdfTools.ExtractPagesAsync(FileClassifier.Classify(merged), "1-2,5");
        Assert.Equal(3, PdfTools.Pages(picked));
    }

    [Theory]
    [InlineData("1-3,5", 10, 4)] [InlineData("2-z", 5, 4)] [InlineData("z", 3, 1)] [InlineData("3-1", 3, 3)]
    public void PageRanges(string range, int pages, int expected) => Assert.Equal(expected, PdfTools.CountRange(range, pages));

    [Theory]
    [InlineData("0")] [InlineData("1-99")] [InlineData("a")] [InlineData("")]
    public void BadRanges(string range) => Assert.Throws<ArgumentException>(() => PdfTools.CountRange(range, 5));

    [Fact]
    public async Task RotateCompressProtectUnlock()
    {
        if (!Ready()) return;
        var file = Pdf("doc.pdf", 2);
        var rotated = await PdfTools.RotatePagesAsync(file, 90);
        using (var doc = PdfDocument.Open(rotated)) Assert.All(doc.GetPages(), p => Assert.Equal(90, p.Rotation.Value));
        var compressed = await PdfTools.CompressAsync(file);
        Assert.Equal(2, PdfTools.Pages(compressed));
        var locked = await PdfTools.ProtectAsync(file, "geheim123");
        Assert.ThrowsAny<Exception>(() => PdfTools.Pages(locked));
        Assert.Equal(2, PdfTools.Pages(locked, "geheim123"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => PdfTools.UnlockAsync(FileClassifier.Classify(locked), "falsch"));
        var unlocked = await PdfTools.UnlockAsync(FileClassifier.Classify(locked), "geheim123");
        Assert.Equal(2, PdfTools.Pages(unlocked));
    }

    [Fact]
    public async Task WatermarkAndPageNumbersAreOnEveryPage()
    {
        if (!Ready()) return;
        var file = Pdf("report.pdf", 3);
        var marked = await PdfTools.WatermarkAsync(file, "VERTRAULICH", PdfFixtures.SystemFont());
        var numbered = await PdfTools.PageNumbersAsync(file, PdfFixtures.SystemFont());
        using (var doc = PdfDocument.Open(marked)) Assert.All(doc.GetPages(), p => Assert.Contains("VERTRAULICH", p.Text));
        using (var doc = PdfDocument.Open(numbered))
            foreach (var p in doc.GetPages()) Assert.Contains($"{p.Number} / 3", p.Text);
    }

    [Fact]
    public async Task ImagesAreExtracted()
    {
        var images = Path.Combine(dir, "pics");
        Directory.CreateDirectory(images);
        var jpg = ImageFixtures.Create(images, "jpg");
        var png = ImageFixtures.Create(images, "png");
        var pdf = await ImageTools.MakePdfAsync([FileClassifier.Classify(jpg), FileClassifier.Classify(png)]);
        var folder = await PdfTools.ExtractImagesAsync(FileClassifier.Classify(pdf));
        Assert.Equal(2, Directory.GetFiles(folder).Length);
        var noImages = Pdf("text only.pdf", 1);
        await Assert.ThrowsAsync<InvalidDataException>(() => PdfTools.ExtractImagesAsync(noImages));
    }
}

public class SmallToolsTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-small-").FullName;
    public void Dispose() => TestDirectory.Delete(dir);

    private ClassifiedFile Write(string name, string content)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return FileClassifier.Classify(path);
    }

    [Fact]
    public async Task JsonPrettyAndMinify()
    {
        var file = Write("data.json", "{\"a\":1,\"b\":[1,2],\"c\":\"Grüße\"}");
        var pretty = File.ReadAllText(await DataTools.ReformatAsync(file, pretty: true));
        Assert.Contains("\n  \"a\": 1", pretty);
        Assert.Contains("Grüße", pretty);
        var min = File.ReadAllText(await DataTools.ReformatAsync(FileClassifier.Classify(Path.Combine(dir, "data-pretty.json")), pretty: false));
        Assert.Equal("{\"a\":1,\"b\":[1,2],\"c\":\"Grüße\"}", min);
    }

    [Fact]
    public async Task XmlPrettyAndMinify()
    {
        var file = Write("data.xml", "<?xml version=\"1.0\" encoding=\"utf-8\"?><a x=\"1\"><b>Text</b><c/></a>");
        var pretty = File.ReadAllText(await DataTools.ReformatAsync(file, pretty: true));
        Assert.Contains("\n  <b>Text</b>", pretty);
        Assert.Contains("encoding=\"utf-8\"", pretty);
        var min = File.ReadAllText(await DataTools.ReformatAsync(FileClassifier.Classify(Path.Combine(dir, "data-pretty.xml")), pretty: false));
        Assert.DoesNotContain("\n  <b>", min);
        Assert.Contains("<b>Text</b>", min);
    }

    [Fact]
    public async Task ArchiveExtractAndTest()
    {
        var src = Path.Combine(dir, "src");
        Directory.CreateDirectory(Path.Combine(src, "sub"));
        File.WriteAllText(Path.Combine(src, "a.txt"), "a");
        File.WriteAllText(Path.Combine(src, "sub", "b.txt"), "bb");
        var zip = Path.Combine(dir, "Paket Ü.zip");
        ZipFile.CreateFromDirectory(src, zip);
        var file = FileClassifier.Classify(zip);
        var (count, bytes) = await ArchiveTools.TestAsync(file);
        Assert.Equal((2, 3L), (count, bytes));
        var folder = await ArchiveTools.ExtractAsync(file);
        Assert.Equal(Path.Combine(dir, "Paket Ü"), folder);
        Assert.Equal("bb", File.ReadAllText(Path.Combine(folder, "sub", "b.txt")));
        Assert.Equal(3, Directory.GetFileSystemEntries(dir).Length);   // src, zip, new folder — nothing else
    }

    [Fact]
    public async Task SubtitleShift()
    {
        var file = Write("film.srt", "1\n00:00:01,000 --> 00:00:02,000\nHallo\n\n2\n00:00:03,000 --> 00:00:04,000\nWelt\n\n");
        var shifted = SubtitleEngine.Parse(File.ReadAllText(await SubtitleTools.ShiftAsync(file, TimeSpan.FromMilliseconds(-500))), "srt");
        Assert.Equal(TimeSpan.FromMilliseconds(500), shifted[0].Start);
        Assert.Equal(TimeSpan.FromMilliseconds(3500), shifted[1].End);
    }
}

public class CodeReaderTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-qr-").FullName;
    public void Dispose() => TestDirectory.Delete(dir);

    private string QrPng(string text)
    {
        var matrix = new ZXing.QrCode.QRCodeWriter().encode(text, ZXing.BarcodeFormat.QR_CODE, 300, 300);
        using var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.White, (uint)matrix.Width, (uint)matrix.Height);
        using (var pixels = image.GetPixels())
            for (var y = 0; y < matrix.Height; y++)
                for (var x = 0; x < matrix.Width; x++)
                    if (matrix[x, y]) pixels.SetPixel(x, y, [0, 0, 0]);
        var path = Path.Combine(dir, "qr.png");
        image.Write(path, ImageMagick.MagickFormat.Png);
        return path;
    }

    [Fact]
    public void ReadsQrCodeWithUnicode()
    {
        var codes = WinFlow.Engines.Tools.CodeReader.Read(QrPng("https://example.com/größe?q=1"));
        var code = Assert.Single(codes);
        Assert.Equal("QR CODE", code.Format);
        Assert.Equal("https://example.com/größe?q=1", code.Text);
    }

    [Fact]
    public void PictureWithoutCodeGivesNothing() =>
        Assert.Empty(WinFlow.Engines.Tools.CodeReader.Read(ImageFixtures.Create(dir, "png")));
}

public class ToolLocationTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-locate-").FullName;
    public void Dispose() => TestDirectory.Delete(dir);

    private string Touch(params string[] parts)
    {
        var path = Path.Combine([dir, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    [Fact]
    public void BundledToolsInTheirOwnOrASiblingFolderComeBeforePath()
    {
        var tools = Path.Combine(dir, "tools");
        var ffmpeg = Touch("tools", "ffmpeg", Exe("ffmpeg"));
        var ffprobe = Touch("tools", "ffmpeg", Exe("ffprobe"));     // shipped together with ffmpeg
        var qpdf = Touch("tools", "qpdf", Exe("qpdf"));
        var onPath = Touch("bin", Exe("ffprobe"));
        var path = Path.GetDirectoryName(onPath);
        Assert.Equal(ffmpeg, ExternalTool.Locate("ffmpeg", tools, path));
        Assert.Equal(ffprobe, ExternalTool.Locate("ffprobe", tools, path));
        Assert.Equal(qpdf, ExternalTool.Locate("qpdf", tools, path));
        Assert.Equal(onPath, ExternalTool.Locate("ffprobe", Path.Combine(dir, "missing"), path));
        Assert.Null(ExternalTool.Locate("nothing", tools, path));
    }
}
