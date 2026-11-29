using ImageMagick;
using WinFlow.Core.Files;
using WinFlow.Engines.Tools;
using Xunit;
using Orientation = ImageMagick.Orientation;

namespace WinFlow.Engines.Tests;

public class ImageToolsTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-tools-").FullName;
    public void Dispose() => TestDirectory.Delete(dir);

    private ClassifiedFile Fixture(string id) => FileClassifier.Classify(ImageFixtures.Create(dir, id));

    private static IMagickColor<byte> Pixel(string path, int x, int y)
    {
        using var image = new MagickImage(path);
        image.AutoOrient();
        using var pixels = image.GetPixels();
        return pixels.GetPixel(x, y).ToColor()!;
    }

    [Fact]
    public async Task CropKeepsExactlyTheChosenArea()
    {
        var file = Fixture("png");
        var before = File.ReadAllBytes(file.Path);
        var output = await ImageTools.CropAsync(file, 160, 100, 160, 140);
        Assert.EndsWith("photo-cropped.png", output);
        using var image = new MagickImage(output);
        Assert.Equal((160u, 140u), (image.Width, image.Height));
        var c = Pixel(output, 80, 70);
        Assert.True(c.B > 200 && c.R < 50, $"{c}");
        Assert.Equal(before, File.ReadAllBytes(file.Path));
    }

    [Fact]
    public async Task CropOutsideTheImageIsRefused()
    {
        var file = Fixture("png");
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ImageTools.CropAsync(file, 300, 0, 100, 100));
        Assert.Single(Directory.GetFiles(dir));
    }

    [Fact]
    public void AspectRectangle()
    {
        Assert.Equal((40, 0, 240, 240), ImageTools.CenteredAspect(320, 240, 1.0));
        Assert.Equal((0, 30, 320, 180), ImageTools.CenteredAspect(320, 240, 16.0 / 9));
    }

    [Theory]
    [InlineData(RotateOperation.Right90, 240, 320)]
    [InlineData(RotateOperation.Left90, 240, 320)]
    [InlineData(RotateOperation.Rotate180, 320, 240)]
    [InlineData(RotateOperation.FlipHorizontal, 320, 240)]
    public async Task RotatePngReencodesLosslessly(RotateOperation op, int w, int h)
    {
        var output = await ImageTools.RotateAsync(Fixture("png"), op);
        using var image = new MagickImage(output);
        Assert.Equal(((uint)w, (uint)h), (image.Width, image.Height));
        // Where does the red half end up?
        var (rx, ry) = op switch
        {
            RotateOperation.Right90 => (w / 2, h / 4),          // red on top
            RotateOperation.Left90 => (w / 2, h * 3 / 4),       // red at the bottom
            _ => (w * 3 / 4, h / 2),                             // red on the right (mid-height: the transparent band moves)
        };
        var c = Pixel(output, rx, ry);
        Assert.True(c.R > 200 && c.B < 60, $"{op}: {c}");
    }

    [Fact]
    public async Task RotateJpegChangesOnlyTheOrientation()
    {
        var path = Path.Combine(dir, "camera.jpg");
        using (var image = ImageFixtures.RedBlue())
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)1);
            exif.SetValue(ExifTag.Make, "TestCam");
            image.SetProfile(exif);
            image.Write(path, MagickFormat.Jpeg);
        }
        var original = File.ReadAllBytes(path);
        var output = await ImageTools.RotateAsync(FileClassifier.Classify(path), RotateOperation.Right90);
        var rotated = File.ReadAllBytes(output);
        Assert.Equal(original.Length, rotated.Length);
        Assert.Equal(1, original.Zip(rotated).Count(p => p.First != p.Second));   // exactly one byte: the orientation
        using var check = new MagickImage(output);
        Assert.Equal(Orientation.RightTop, check.Orientation);
        check.AutoOrient();
        Assert.Equal((240u, 320u), (check.Width, check.Height));
    }

    [Fact]
    public async Task SeveralStepsAreCombined()
    {
        var file = Fixture("png");
        // ↻ ↻ ↻ = ↺
        var output = await ImageTools.RotateAsync(file, [RotateOperation.Right90, RotateOperation.Right90, RotateOperation.Right90]);
        var c = Pixel(output, 120, 240);
        Assert.True(c.R > 200 && c.B < 60, $"red should be at the bottom: {c}");
        // ↻ ⇋ (rotate then mirror) = transpose
        var t = await ImageTools.RotateAsync(file, [RotateOperation.Right90, RotateOperation.FlipHorizontal]);
        using (var image = new MagickImage(t)) Assert.Equal((240u, 320u), (image.Width, image.Height));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ImageTools.RotateAsync(file, [RotateOperation.Left90, RotateOperation.Right90]));
    }

    [Theory]
    [InlineData(Orientation.TopLeft, RotateOperation.Right90, Orientation.RightTop)]
    [InlineData(Orientation.RightTop, RotateOperation.Right90, Orientation.BottomRight)]
    [InlineData(Orientation.BottomRight, RotateOperation.Left90, Orientation.RightTop)]
    [InlineData(Orientation.TopLeft, RotateOperation.FlipHorizontal, Orientation.TopRight)]
    [InlineData(Orientation.TopLeft, RotateOperation.FlipVertical, Orientation.BottomLeft)]
    [InlineData(Orientation.LeftBottom, RotateOperation.Rotate180, Orientation.RightTop)]
    public void OrientationComposition(Orientation current, RotateOperation op, Orientation expected) =>
        Assert.Equal(expected, ImageTools.Compose(current, op));

    [Fact]
    public async Task EnhanceChangesThePixels()
    {
        var file = Fixture("png");
        var brighter = await ImageTools.AdjustAsync(file, new Adjustments { Brightness = 60 });
        var gray = await ImageTools.AdjustAsync(file, new Adjustments { Saturation = -100 });
        var before = Pixel(file.Path, 240, 180);
        var after = Pixel(brighter, 240, 180);
        Assert.True(after.R + after.G + after.B > before.R + before.G + before.B, $"{before} → {after}");
        var g = Pixel(gray, 240, 180);
        Assert.True(Math.Abs(g.R - g.B) < 10 && Math.Abs(g.G - g.B) < 10, $"not grey: {g}");
        var warm = Pixel(await ImageTools.AdjustAsync(file, new Adjustments { Temperature = 100 }), 240, 180);
        Assert.True(warm.R > before.R || warm.B < before.B, $"not warmer: {before} → {warm}");
    }

    [Fact]
    public async Task CompressMakesJpegSmallerAndTargetSizeIsHonest()
    {
        var path = Path.Combine(dir, "noise.jpg");
        using (var noise = new MagickImage("plasma:", 800, 600)) { noise.Quality = 98; noise.Write(path, MagickFormat.Jpeg); }
        var file = FileClassifier.Classify(path);
        var output = await ImageTools.CompressAsync(file, 50);
        Assert.True(new FileInfo(output).Length < new FileInfo(path).Length);
        var target = new FileInfo(path).Length / 3;
        var quality = ImageTools.QualityForSize(path, "jpg", target);
        Assert.NotNull(quality);
        Assert.True(ImageTools.EncodedSize(path, "jpg", quality!.Value) <= target);
        Assert.Null(ImageTools.QualityForSize(path, "jpg", 500));   // unreachable: not pretended
    }

    [Fact]
    public async Task ResizeBackgroundAndPdf()
    {
        var file = Fixture("png");
        using (var resized = new MagickImage(await ImageTools.ResizeAsync(file, 160, 120))) Assert.Equal((160u, 120u), (resized.Width, resized.Height));
        var bg = await ImageTools.BackgroundAsync(file, MagickColors.Yellow);
        using (var image = new MagickImage(bg)) Assert.False(image.HasAlpha);
        var top = Pixel(bg, 10, 10);
        Assert.True(top.R > 230 && top.G > 230 && top.B < 30, $"{top}");
        var second = FileClassifier.Classify(ImageFixtures.Create(dir, "jpg"));
        var pdf = await ImageTools.MakePdfAsync([file, second]);
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
        Assert.Equal(2, doc.NumberOfPages);
    }

    private string JpegWithMetadata()
    {
        var path = Path.Combine(dir, "geo.jpg");
        using var image = ImageFixtures.RedBlue();
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Artist, "Anna Muster");
        exif.SetValue(ExifTag.ImageDescription, "Ferien");
        exif.SetValue(ExifTag.Make, "TestCam");
        exif.SetValue(ExifTag.GPSLatitudeRef, "N");
        exif.SetValue(ExifTag.GPSLatitude, [new Rational(47, 1), new Rational(22, 1), new Rational(0, 1)]);
        exif.SetValue(ExifTag.GPSLongitudeRef, "E");
        exif.SetValue(ExifTag.GPSLongitude, [new Rational(8, 1), new Rational(32, 1), new Rational(0, 1)]);
        image.SetProfile(exif);
        image.Write(path, MagickFormat.Jpeg);
        return path;
    }

    [Fact]
    public async Task MetadataIsReadEditedAndLocationRemoved()
    {
        var path = JpegWithMetadata();
        var before = File.ReadAllBytes(path);
        var entries = ImageTools.ReadMetadata(path);
        Assert.Contains(entries, e => e.Key == "Artist" && e.Value == "Anna Muster" && e.Editable);
        Assert.Contains(entries, e => e.Key == "GPSLatitude" && e.Sensitive && e.Group == "Location");
        var output = await ImageTools.WriteMetadataAsync(FileClassifier.Classify(path),
            new Dictionary<string, string> { ["Artist"] = "Max Beispiel", ["ImageDescription"] = "" }, removeLocation: true, removeAll: false);
        var after = ImageTools.ReadMetadata(output);
        Assert.Contains(after, e => e.Key == "Artist" && e.Value == "Max Beispiel");
        Assert.Contains(after, e => e.Key == "ImageDescription" && e.Value == "");
        Assert.Contains(after, e => e.Key == "Make" && e.Value == "TestCam");
        Assert.DoesNotContain(after, e => e.Key.StartsWith("GPS", StringComparison.Ordinal));
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task CleanRemovesEveryProfile()
    {
        var path = JpegWithMetadata();
        var output = await ImageTools.WriteMetadataAsync(FileClassifier.Classify(path), new Dictionary<string, string>(), removeLocation: false, removeAll: true);
        Assert.EndsWith("geo-clean.jpg", output);
        using var image = new MagickImage(output);
        Assert.Null(image.GetExifProfile());
        Assert.Null(image.GetXmpProfile());
        Assert.Equal((320u, 240u), (image.Width, image.Height));
    }
}

public class RawExportTests
{
    [Fact]
    public void BilevelImagesExportEightBitsPerSample()
    {
        using var image = new MagickImage(MagickColors.White, 100, 50);
        image.Draw(new ImageMagick.Drawing.Drawables().FillColor(MagickColors.Black).Rectangle(0, 0, 49, 49));
        using var stream = new MemoryStream();
        image.Write(stream, MagickFormat.Png);
        using var reloaded = new MagickImage(stream.ToArray());
        reloaded.Depth = 8;
        Assert.Equal(100 * 50 * 4, reloaded.ToByteArray(MagickFormat.Bgra).Length);
    }
}
