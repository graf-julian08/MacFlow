using ImageMagick;
using ImageMagick.Drawing;

// WinFlow icon: MacFlow's radial wheel — seven segments, one orange, white centre.
static MagickImage Render(int size)
{
    const int S = 1024;
    var image = new MagickImage(MagickColors.Transparent, S, S);
    var c = S / 2.0;
    var draw = new Drawables();
    // Soft disc behind the wheel
    draw.FillColor(new MagickColor("#2B2B2F")).Circle(c, c, c, c - 470);
    var outer = 430.0;
    var inner = 190.0;
    var count = 7;
    var gap = 0.075;
    for (var i = 0; i < count; i++)
    {
        var slice = 2 * Math.PI / count;
        var mid = i * slice - Math.PI / 2;
        var a0 = mid - slice / 2 + gap / 2;
        var a1 = mid + slice / 2 - gap / 2;
        var points = new List<PointD>();
        for (var t = 0; t <= 24; t++) { var a = a0 + (a1 - a0) * t / 24; points.Add(new PointD(c + outer * Math.Cos(a), c + outer * Math.Sin(a))); }
        for (var t = 24; t >= 0; t--) { var a = a0 + (a1 - a0) * t / 24; points.Add(new PointD(c + inner * Math.Cos(a), c + inner * Math.Sin(a))); }
        draw.FillColor(i == 0 ? new MagickColor("#FF9500") : new MagickColor("#F5F5F7")).Polygon(points);
    }
    draw.FillColor(new MagickColor("#FFFFFF")).Circle(c, c, c, c - 120);
    draw.FillColor(new MagickColor("#FF9500")).Circle(c, c, c, c - 42);
    draw.Draw(image);
    image.FilterType = FilterType.Lanczos;
    image.Resize((uint)size, (uint)size);
    return image;
}

var output = args.Length > 0 ? args[0] : "WinFlow.ico";
using var icon = new MagickImageCollection();
foreach (var size in new[] { 256, 128, 64, 48, 32, 24, 16 }) icon.Add(Render(size));
icon.Write(output, MagickFormat.Ico);
if (args.Length > 1) { using var big = Render(512); big.Write(args[1], MagickFormat.Png); }
Console.WriteLine($"Icon written to {output}");
