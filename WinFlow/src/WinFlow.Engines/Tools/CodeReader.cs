using ImageMagick;
using ZXing;
using ZXing.Common;

namespace WinFlow.Engines.Tools;

/// <summary>Reads QR codes and barcodes from pictures (ZXing.Net, Apache-2.0).</summary>
public static class CodeReader
{
    public sealed record Code(string Format, string Text);

    public static IReadOnlyList<Code> Read(string path)
    {
        using var image = ImageTools.LoadUpright(path);
        if (image.HasAlpha) { image.BackgroundColor = MagickColors.White; image.Alpha(AlphaAction.Remove); }
        // Raw export uses the image's depth: bilevel pictures would come out as 1 bit per sample.
        image.Depth = 8;
        var pixels = image.ToByteArray(MagickFormat.Rgb);
        var source = new RGBLuminanceSource(pixels, (int)image.Width, (int)image.Height, RGBLuminanceSource.BitmapFormat.RGB24);
        var reader = new MultiFormatReader();
        var hints = new Dictionary<DecodeHintType, object> { [DecodeHintType.TRY_HARDER] = true };
        var multi = new ZXing.Multi.GenericMultipleBarcodeReader(reader);
        var results = multi.decodeMultiple(new BinaryBitmap(new HybridBinarizer(source)), hints)
                      ?? (reader.decode(new BinaryBitmap(new HybridBinarizer(source)), hints) is { } single ? [single] : []);
        return results.Select(r => new Code(r.BarcodeFormat.ToString().Replace("_", " "), r.Text)).Distinct().ToList();
    }
}
