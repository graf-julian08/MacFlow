using ImageMagick;

namespace WinFlow.Engines.Tests;

/// <summary>
/// Real image files for every readable format. Content: left half red,
/// right half blue (320×240), so tests can check pixels, not just files.
/// </summary>
internal static class ImageFixtures
{
    public const int Width = 320, Height = 240;

    public static MagickImage RedBlue(bool alpha = false)
    {
        var image = new MagickImage(MagickColors.Blue, Width, Height);
        image.Draw(new ImageMagick.Drawing.Drawables().FillColor(MagickColors.Red).Rectangle(0, 0, Width / 2 - 1, Height - 1));
        if (alpha)
        {
            // Top quarter fully transparent (copied, not blended).
            image.Alpha(AlphaAction.Set);
            using var clear = new MagickImage(MagickColors.Transparent, Width, Height / 4);
            image.Composite(clear, 0, 0, CompositeOperator.Copy);
        }
        return image;
    }

    /// <summary>Writes a fixture for a format id into the folder and returns its path.</summary>
    public static string Create(string dir, string id)
    {
        var path = Path.Combine(dir, id switch
        {
            "jpg" => "photo Ü.jpg",
            "tiff" => "pages.tiff",
            "gif" => "anim.gif",
            "svg" => "vector.svg",
            "heic" => "photo.heic",
            _ => "photo." + WinFlow.Core.Formats.FormatRegistry.Require(id).PrimaryExtension,
        });
        switch (id)
        {
            case "heic":
                File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "photo.heic"), path, overwrite: true);
                break;
            case "svg":
                File.WriteAllText(path, $"""
                    <svg xmlns="http://www.w3.org/2000/svg" width="{Width / 2}" height="{Height / 2}" viewBox="0 0 {Width} {Height}">
                      <rect x="0" y="0" width="{Width / 2}" height="{Height}" fill="#ff0000"/>
                      <rect x="{Width / 2}" y="0" width="{Width / 2}" height="{Height}" fill="#0000ff"/>
                    </svg>
                    """);
                break;
            case "gif":
            {
                using var frames = new MagickImageCollection();
                for (var i = 0; i < 3; i++)
                {
                    // Frames must differ, or encoders rightly merge them.
                    var frame = RedBlue();
                    frame.Draw(new ImageMagick.Drawing.Drawables().FillColor(MagickColors.White).Rectangle(10 + i * 20, 10, 20 + i * 20, 20));
                    frame.AnimationDelay = 20;
                    frames.Add(frame);
                }
                frames.Write(path, MagickFormat.Gif);
                break;
            }
            case "tiff":
            {
                using var pages = new MagickImageCollection { RedBlue(), RedBlue() };
                pages.Write(path, MagickFormat.Tiff);
                break;
            }
            case "ico":
            {
                using var icon = RedBlue(alpha: true);
                icon.Resize(new MagickGeometry(256, 192) { IgnoreAspectRatio = true });
                icon.Write(path, MagickFormat.Ico);
                break;
            }
            default:
            {
                using var image = RedBlue(alpha: id is "png" or "webp" or "tiff" or "tga" or "psd" or "avif" or "jxl" or "exr");
                var format = id switch
                {
                    "jpg" => MagickFormat.Jpeg, "png" => MagickFormat.Png, "webp" => MagickFormat.WebP, "avif" => MagickFormat.Avif,
                    "bmp" => MagickFormat.Bmp, "jp2" => MagickFormat.Jp2, "jxl" => MagickFormat.Jxl, "psd" => MagickFormat.Psd,
                    "tga" => MagickFormat.Tga, "exr" => MagickFormat.Exr, _ => throw new NotSupportedException(id),
                };
                image.Write(path, format);
                break;
            }
        }
        return path;
    }

    /// <summary>Size of the fixture after conversion (SVG renders at 2×, ICO is scaled).</summary>
    public static (int W, int H) ExpectedSize(string from) => from switch
    {
        "ico" => (256, 192),
        "svg" => (Width, Height),   // 160×120 at 192 dpi
        _ => (Width, Height),
    };
}
