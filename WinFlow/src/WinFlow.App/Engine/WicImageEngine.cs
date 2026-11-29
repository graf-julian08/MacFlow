using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinFlow.Core.Files;

namespace WinFlow.App.Engine;

/// <summary>
/// Image conversion with the Windows Imaging Component, which ships with
/// Windows (no extra download). Decodes the first frame, applies the EXIF
/// orientation, re-encodes, then decodes the result again to verify it.
/// </summary>
internal static class WicImageEngine
{
    /// <summary>Target formats WIC can encode, by format id.</summary>
    public static readonly IReadOnlyList<string> Targets = ["jpg", "png", "bmp", "tiff", "gif"];

    /// <summary>Input formats Windows decodes out of the box.</summary>
    public static readonly IReadOnlySet<string> Inputs = new HashSet<string> { "jpg", "png", "bmp", "tiff", "gif", "ico" };

    public static Task<string> ConvertAsync(ClassifiedFile file, string target, CancellationToken cancellation) => Task.Run(async () =>
    {
        var source = Decode(file.Path);
        var directory = Path.GetDirectoryName(file.Path)!;
        return await SafeOutput.PublishAsync(directory, OutputPaths.BaseName(file.Path), target,
            (temp, _) => { Encode(source, target, temp); return Task.CompletedTask; },
            (temp, _) => Task.FromResult(Verify(temp, source.PixelWidth, source.PixelHeight)),
            cancellation);
    }, cancellation);

    /// <summary>First frame, upright (EXIF orientation applied), frozen for use on any thread.</summary>
    public static BitmapSource Decode(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];
        frame = ApplyOrientation(frame, Orientation(decoder.Frames[0]));
        frame.Freeze();
        return frame;
    }

    private static int Orientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata meta)
            {
                foreach (var query in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}" })
                {
                    if (meta.ContainsQuery(query) && meta.GetQuery(query) is ushort value) return value;
                }
            }
        }
        catch (NotSupportedException) { }
        catch (InvalidOperationException) { }
        return 1;
    }

    private static BitmapSource ApplyOrientation(BitmapSource image, int orientation)
    {
        Transform? transform = orientation switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
            6 => new RotateTransform(90),
            7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
            8 => new RotateTransform(270),
            _ => null,
        };
        return transform is null ? image : new TransformedBitmap(image, transform);
    }

    private static void Encode(BitmapSource image, string target, string path)
    {
        BitmapEncoder encoder = target switch
        {
            "jpg" => new JpegBitmapEncoder { QualityLevel = 92 },
            "png" => new PngBitmapEncoder(),
            "bmp" => new BmpBitmapEncoder(),
            "tiff" => new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw },
            "gif" => new GifBitmapEncoder(),
            _ => throw new NotSupportedException($"WIC cannot write {target}."),
        };
        // Formats without transparency get a white background instead of black.
        var frame = target is "jpg" or "bmp" && HasAlpha(image) ? Flatten(image) : image;
        encoder.Frames.Add(BitmapFrame.Create(frame));
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        encoder.Save(stream);
    }

    private static bool HasAlpha(BitmapSource image) =>
        image.Format == PixelFormats.Bgra32 || image.Format == PixelFormats.Pbgra32 || image.Format == PixelFormats.Prgba64 ||
        image.Format == PixelFormats.Rgba64 || image.Format == PixelFormats.Rgba128Float || image.Format == PixelFormats.Prgba128Float ||
        (image.Palette?.Colors.Any(c => c.A < 255) ?? false);

    private static BitmapSource Flatten(BitmapSource image)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var rect = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
            dc.DrawRectangle(Brushes.White, null, rect);
            dc.DrawImage(image, rect);
        }
        var bitmap = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0);
        converted.Freeze();
        return converted;
    }

    /// <summary>Decodes the written file again; null when it is a valid image of the expected size.</summary>
    private static string? Verify(string path, int width, int height)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            return frame.PixelWidth == width && frame.PixelHeight == height
                ? null
                : $"The result has the wrong size ({frame.PixelWidth}×{frame.PixelHeight}).";
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or InvalidOperationException)
        {
            return "The result could not be read back: " + e.Message;
        }
    }
}
