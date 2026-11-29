using ImageMagick;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;
using Xunit;
using Xunit.Abstractions;

namespace WinFlow.Engines.Tests;

public class ImageEngineTests(ITestOutputHelper output) : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-img-").FullName;
    private static readonly ImageEngine Engine = new();
    public void Dispose() => TestDirectory.Delete(dir);

    public static IEnumerable<object[]> Routes() =>
        Engine.Routes.Where(r => r.From != "raw").Select(r => new object[] { r.From, r.To });

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task EveryRouteProducesTheRightContent(string from, string to)
    {
        var source = ImageFixtures.Create(dir, from);
        var before = File.ReadAllBytes(source);
        var file = FileClassifier.Classify(source);
        Assert.Equal(from, file.Format!.Id);
        var route = Engine.Routes.Single(r => r.From == from && r.To == to);
        var result = await Engine.ConvertAsync(file, route, ConversionOptions.Default, null, CancellationToken.None);

        var outFile = Assert.Single(result.Files);
        Assert.True(File.Exists(outFile));
        Assert.Equal(FormatRegistry.Require(to).PrimaryExtension, Path.GetExtension(outFile).TrimStart('.'));
        Assert.Equal(before, File.ReadAllBytes(source));                                   // original untouched
        Assert.Empty(Directory.GetFiles(dir, SafeOutput.TempPrefix + "*"));               // no leftovers
        Assert.Equal(to, FileClassifier.Classify(outFile).Format!.Id);                   // content, not just the name

        if (to == "pdf")
        {
            Assert.StartsWith("%PDF-", File.ReadAllText(outFile)[..5]);
            output.WriteLine($"{from} → pdf ok");
            return;
        }
        using var image = new MagickImage(outFile);
        var (w, h) = ImageFixtures.ExpectedSize(from);
        if (to == "ico")
        {
            Assert.True(image.Width <= 256 && image.Height <= 256);
            (w, h) = ((int)image.Width, (int)image.Height);
        }
        else
        {
            Assert.Equal((uint)w, image.Width);
            Assert.Equal((uint)h, image.Height);
        }
        // Pixels: red on the left, blue on the right (sampled below any transparent band).
        using var pixels = image.GetPixels();
        var left = pixels.GetPixel(w / 4, h * 3 / 4).ToColor()!;
        var right = pixels.GetPixel(w * 3 / 4, h * 3 / 4).ToColor()!;
        Assert.True(left.R > 180 && left.B < 90, $"left pixel {left}");
        Assert.True(right.B > 180 && right.R < 90, $"right pixel {right}");
        output.WriteLine($"{from} → {to}: {image.Format} {image.Width}×{image.Height} [{route.Status}]");
    }

    [Fact]
    public async Task AlphaBecomesWhiteInJpeg()
    {
        var source = ImageFixtures.Create(dir, "png");
        var route = Engine.Routes.Single(r => r.From == "png" && r.To == "jpg");
        var result = await Engine.ConvertAsync(FileClassifier.Classify(source), route, ConversionOptions.Default, null, CancellationToken.None);
        using var image = new MagickImage(result.Files[0]);
        using var pixels = image.GetPixels();
        var top = pixels.GetPixel(10, 10).ToColor()!;      // was fully transparent
        Assert.True(top.R > 235 && top.G > 235 && top.B > 235, $"transparent area must become white: {top}");
    }

    [Fact]
    public async Task AnimationAndPagesAreKeptWhereTheTargetCan()
    {
        var gif = FileClassifier.Classify(ImageFixtures.Create(dir, "gif"));
        var webp = await Engine.ConvertAsync(gif, Engine.Routes.Single(r => r.From == "gif" && r.To == "webp"), ConversionOptions.Default, null, default);
        using (var frames = new MagickImageCollection(webp.Files[0])) Assert.Equal(3, frames.Count);
        var jpg = await Engine.ConvertAsync(gif, Engine.Routes.Single(r => r.From == "gif" && r.To == "jpg"), ConversionOptions.Default, null, default);
        Assert.Equal(SupportStatus.Limited, Engine.Routes.Single(r => r.From == "gif" && r.To == "jpg").Status);
        Assert.Single(jpg.Files);

        var tiff = FileClassifier.Classify(ImageFixtures.Create(dir, "tiff"));
        var pdf = await Engine.ConvertAsync(tiff, Engine.Routes.Single(r => r.From == "tiff" && r.To == "pdf"), ConversionOptions.Default, null, default);
        var text = File.ReadAllText(pdf.Files[0], System.Text.Encoding.Latin1);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page[^s]").Count);
    }

    [Fact]
    public async Task ExistingResultIsNeverOverwritten()
    {
        var source = ImageFixtures.Create(dir, "png");
        File.WriteAllText(Path.Combine(dir, "photo.jpg"), "keep me");
        var route = Engine.Routes.Single(r => r.From == "png" && r.To == "jpg");
        var result = await Engine.ConvertAsync(FileClassifier.Classify(source), route, ConversionOptions.Default, null, default);
        Assert.Equal(Path.Combine(dir, "photo (2).jpg"), result.Files[0]);
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(dir, "photo.jpg")));
    }

    [Fact]
    public async Task MisnamedFileIsConvertedByContent()
    {
        var real = ImageFixtures.Create(dir, "jpg");
        var misnamed = Path.Combine(dir, "misnamed.png");
        File.Move(real, misnamed);
        var file = FileClassifier.Classify(misnamed);
        Assert.Equal("jpg", file.Format!.Id);
        var result = await Engine.ConvertAsync(file, Engine.Routes.Single(r => r.From == "jpg" && r.To == "png"), ConversionOptions.Default, null, default);
        Assert.Equal("png", FileClassifier.Classify(result.Files[0]).Format!.Id);
    }

    [Fact]
    public async Task CorruptAndEmptyInputsFailWithoutLeavingFiles()
    {
        var corrupt = Path.Combine(dir, "corrupt.png");
        File.WriteAllBytes(corrupt, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3]);
        var route = Engine.Routes.Single(r => r.From == "png" && r.To == "jpg");
        await Assert.ThrowsAnyAsync<Exception>(() => Engine.ConvertAsync(FileClassifier.Classify(corrupt), route, ConversionOptions.Default, null, default));
        var empty = Path.Combine(dir, "empty.png");
        File.WriteAllBytes(empty, []);
        await Assert.ThrowsAnyAsync<Exception>(() => Engine.ConvertAsync(FileClassifier.Classify(empty), route, ConversionOptions.Default, null, default));
        Assert.Equal(2, Directory.GetFiles(dir).Length);
    }

    [Fact]
    public async Task CancellationLeavesNothing()
    {
        var source = ImageFixtures.Create(dir, "png");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var route = Engine.Routes.Single(r => r.From == "png" && r.To == "webp");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Engine.ConvertAsync(FileClassifier.Classify(source), route, ConversionOptions.Default, null, cts.Token));
        Assert.Single(Directory.GetFiles(dir));
    }
}

public class SourceHandleTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-handle-").FullName;
    public void Dispose() => TestDirectory.Delete(dir);

    [Theory]
    [InlineData("avif")] [InlineData("heic")] [InlineData("png")] [InlineData("tiff")] [InlineData("svg")]
    public async Task OriginalCanBeDeletedRightAfterConverting(string from)
    {
        var engine = new ImageEngine();
        var source = ImageFixtures.Create(dir, from);
        var route = engine.Routes.First(r => r.From == from && r.To == "jpg");
        await engine.ConvertAsync(WinFlow.Core.Files.FileClassifier.Classify(source), route, ConversionOptions.Default, null, default);
        // Exclusive open fails if any handle on the original is still open.
        using (new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        File.Delete(source);
        Assert.False(File.Exists(source));
    }
}
