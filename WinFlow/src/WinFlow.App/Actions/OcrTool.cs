using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using ImageMagick;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using WinFlow.Core.Files;

namespace WinFlow.App.Actions;

/// <summary>
/// Text recognition with Windows' own OCR (Windows.Media.Ocr) in the
/// languages installed for the user. Images and scanned PDFs (every page,
/// rendered at 200 dpi) become "Name-ocr.txt".
/// </summary>
internal static class OcrTool
{
    public static OcrEngine Engine() =>
        OcrEngine.TryCreateFromUserProfileLanguages()
        ?? throw new InvalidOperationException("Windows has no text recognition language installed. Add one under Settings → Time & language → Language.");

    private static async Task<string> Recognize(OcrEngine engine, byte[] png)
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.AsBuffer());
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(bitmap);
        return string.Join(Environment.NewLine, result.Lines.Select(l => l.Text));
    }

    private static byte[] Prepare(MagickImage image)
    {
        var max = OcrEngine.MaxImageDimension;
        if (image.Width > max || image.Height > max) image.Resize(new MagickGeometry(max, max));
        if (image.HasAlpha) { image.BackgroundColor = MagickColors.White; image.Alpha(AlphaAction.Remove); }
        return image.ToByteArray(MagickFormat.Png);
    }

    public static async Task<string> RecognizeAsync(ClassifiedFile file, CancellationToken ct)
    {
        var engine = Engine();
        string text;
        if (file.Format?.Id == "pdf")
        {
            var pages = new List<string>();
            var bytes = await File.ReadAllBytesAsync(file.Path, ct);
            var index = 0;
            foreach (var bitmap in PDFtoImage.Conversion.ToImages(bytes, options: new PDFtoImage.RenderOptions(Dpi: 200, BackgroundColor: SkiaSharp.SKColors.White)))
            {
                using (bitmap)
                {
                    ct.ThrowIfCancellationRequested();
                    index++;
                    using var data = SkiaSharp.SKImage.FromBitmap(bitmap).Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                    using var page = new MagickImage(data.ToArray());
                    pages.Add($"— Page {index} —{Environment.NewLine}{await Recognize(engine, Prepare(page))}");
                }
            }
            text = string.Join(Environment.NewLine + Environment.NewLine, pages);
        }
        else
        {
            using var image = Engines.Tools.ImageTools.LoadUpright(file.Path);
            text = await Recognize(engine, Prepare(image));
        }
        if (text.Replace("— Page", "").Trim().Length < 2 || !text.Any(char.IsLetterOrDigit)) throw new InvalidDataException("No text was recognised.");
        return await SafeOutput.PublishAsync(Path.GetDirectoryName(Path.GetFullPath(file.Path))!, OutputPaths.BaseName(file.Path) + "-ocr", "txt",
            (temp, c) => File.WriteAllTextAsync(temp, text + Environment.NewLine, new System.Text.UTF8Encoding(false), c),
            (temp, _) => Task.FromResult(new FileInfo(temp).Length > 0 ? null : "No text was written."), ct);
    }
}
