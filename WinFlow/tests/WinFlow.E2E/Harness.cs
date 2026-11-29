using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinFlow.E2E;

/// <summary>The WinFlow event log written while WINFLOW_TEST_LOG is set.</summary>
internal sealed class EventLog(string path)
{
    private int consumed;

    public string Path => path;

    public IReadOnlyList<string> Lines()
    {
        if (!File.Exists(path)) return [];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>Marks everything logged so far as seen.</summary>
    public void Mark() => consumed = Lines().Count;

    public IReadOnlyList<string> New() => Lines().Skip(consumed).ToList();

    /// <summary>Waits for a new line containing <paramref name="token"/>.</summary>
    public string? WaitFor(string token, int timeoutMs = 8000)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            var line = New().FirstOrDefault(l => l.Contains(token, StringComparison.Ordinal));
            if (line is not null) return line;
            Thread.Sleep(50);
        }
        return null;
    }

    /// <summary>The event name of a log line ("12:00:00.000 drop-cancel …" → "drop-cancel").</summary>
    public static string Event(string line) => line.Split(' ', 3) is { Length: >= 2 } parts ? parts[1] : line;

    public static string Field(string line, string name)
    {
        // "items" and "outputs" are always the last field and may contain spaces.
        if (name is "items" or "outputs")
        {
            var at = line.IndexOf($" {name}=", StringComparison.Ordinal);
            return at < 0 ? "" : line[(at + name.Length + 2)..];
        }
        var match = Regex.Match(line, $@"(?:^|\s){Regex.Escape(name)}=(\S+)");
        return match.Success ? match.Groups[1].Value : "";
    }
}

/// <summary>Explorer windows driven through UI Automation.</summary>
internal static class Explorer
{
    public static AutomationElement Open(string folder)
    {
        var before = Windows().Select(w => w.Current.NativeWindowHandle).ToHashSet();
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        var name = System.IO.Path.GetFileName(folder);
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 20000)
        {
            // Windows 11 names the window "<folder> - File Explorer" (localised);
            // otherwise take the Explorer window that just appeared.
            var windows = Windows();
            var window = windows.FirstOrDefault(w => w.Current.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                         ?? windows.FirstOrDefault(w => !before.Contains(w.Current.NativeWindowHandle));
            if (window is not null)
            {
                if (window.TryGetCurrentPattern(WindowPattern.Pattern, out var p))
                    ((WindowPattern)p).SetWindowVisualState(WindowVisualState.Normal);
                Thread.Sleep(800);
                return window;
            }
            Thread.Sleep(200);
        }
        throw new TimeoutException($"Explorer window '{name}' did not appear. Open: " +
                                   string.Join(" | ", Windows().Select(w => w.Current.Name)));
    }

    private static List<AutomationElement> Windows() =>
        AutomationElement.RootElement.FindAll(TreeScope.Children,
            new PropertyCondition(AutomationElement.ClassNameProperty, "CabinetWClass")).Cast<AutomationElement>().ToList();

    /// <summary>A file item by name (with or without the hidden extension).</summary>
    public static AutomationElement Item(AutomationElement window, string fileName)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(fileName);
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 10000)
        {
            var items = window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            foreach (AutomationElement item in items)
            {
                var n = item.Current.Name;
                if (n == fileName || n == stem) return item;
            }
            Thread.Sleep(200);
        }
        throw new TimeoutException($"Item '{fileName}' not found in Explorer.");
    }

    public static System.Windows.Point Center(AutomationElement element)
    {
        var r = element.Current.BoundingRectangle;
        // Press on the icon/name: the empty rest of a details row starts a
        // selection rectangle instead of a file drag.
        return new System.Windows.Point(r.Left + Math.Min(26, r.Width / 2), r.Top + r.Height / 2);
    }

    public static void Close(AutomationElement window)
    {
        try
        {
            if (window.TryGetCurrentPattern(WindowPattern.Pattern, out var p)) ((WindowPattern)p).Close();
        }
        catch (ElementNotAvailableException) { }
    }

    /// <summary>Explorer still answers: its window and items are reachable.</summary>
    public static bool Responsive(string folder, string fileName)
    {
        try
        {
            var w = Open(folder);
            Item(w, fileName);
            Close(w);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

/// <summary>Windows' own folder picker, driven through UI Automation.</summary>
internal static class Dialogs
{
    public static AutomationElement WaitForFolderDialog(string title)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 10000)
        {
            var dialog = AutomationElement.RootElement.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
                new PropertyCondition(AutomationElement.NameProperty, title)));
            if (dialog is not null) return dialog;
            Thread.Sleep(200);
        }
        throw new TimeoutException($"Dialog '{title}' did not appear.");
    }

    public static AutomationElement WaitForWindowStartingWith(string prefix)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 10000)
        {
            var window = AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window))
                .Cast<AutomationElement>().FirstOrDefault(w => w.Current.Name.StartsWith(prefix + " —", StringComparison.Ordinal));
            if (window is not null) return window;
            Thread.Sleep(200);
        }
        throw new TimeoutException($"Window '{prefix} — …' did not appear.");
    }

    public static AutomationElement ById(AutomationElement root, string id) =>
        root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id))
        ?? throw new Exception($"control '{id}' not found");

    public static void ChooseFolder(AutomationElement dialog, string folder)
    {
        var edit = dialog.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit))
            .Cast<AutomationElement>()
            .FirstOrDefault(e => e.Current.Name.StartsWith("Folder", StringComparison.OrdinalIgnoreCase))
            ?? throw new Exception("folder field not found");
        ((ValuePattern)edit.GetCurrentPattern(ValuePattern.Pattern)).SetValue(folder);
        Thread.Sleep(300);
        var button = dialog.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
            .Cast<AutomationElement>()
            .FirstOrDefault(b => b.Current.Name.Equals("Select Folder", StringComparison.OrdinalIgnoreCase))
            ?? throw new Exception("Select Folder button not found");
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    }
}

internal static class Files
{
    /// <summary>Target of a .lnk via Windows Script Host (independent of WinFlow).</summary>
    public static string ShortcutTarget(string lnk)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new Exception("WScript.Shell missing");
        dynamic shell = Activator.CreateInstance(type)!;
        return (string)shell.CreateShortcut(lnk).TargetPath;
    }

    public static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>A PNG with transparency and a gradient (real pixel content).</summary>
    public static void WritePng(string path, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            pixels[i] = (byte)(x * 255 / width);
            pixels[i + 1] = (byte)(y * 255 / height);
            pixels[i + 2] = 200;
            pixels[i + 3] = (byte)(x < width / 4 ? 128 : 255);
        }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    public static double MeanBrightness(string path)
    {
        using var stream = File.OpenRead(path);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
        double sum = 0;
        for (var i = 0; i < pixels.Length; i += 4) sum += pixels[i] + pixels[i + 1] + pixels[i + 2];
        return sum / (pixels.Length / 4) / 3;
    }

    public static void WriteJpegWithAuthor(string path, int width, int height, string author)
    {
        var pixels = new byte[width * height * 3];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i % 251);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
        var metadata = new BitmapMetadata("jpg") { Author = new System.Collections.ObjectModel.ReadOnlyCollection<string>([author]) };
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap, null, metadata, null));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>EXIF Artist read through Windows' own WIC decoder.</summary>
    public static string? JpegAuthor(string path)
    {
        using var stream = File.OpenRead(path);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        return frame.Metadata is BitmapMetadata m && m.Author is { Count: > 0 } a ? a[0] : null;
    }

    /// <summary>16-bit stereo PCM WAV with a 440 Hz tone.</summary>
    public static void WriteSineWav(string path, double seconds, double amplitude)
    {
        const int rate = 44100;
        var frames = (int)(rate * seconds);
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8); writer.Write(36 + frames * 4); writer.Write("WAVE"u8);
        writer.Write("fmt "u8); writer.Write(16); writer.Write((short)1); writer.Write((short)2); writer.Write(rate); writer.Write(rate * 4); writer.Write((short)4); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(frames * 4);
        for (var i = 0; i < frames; i++)
        {
            var sample = (short)(Math.Sin(2 * Math.PI * 440 * i / rate) * amplitude * short.MaxValue);
            writer.Write(sample); writer.Write(sample);
        }
    }

    /// <summary>Peak of a 16-bit PCM WAV (0…1).</summary>
    public static double WavPeak(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var data = 12;
        while (data + 8 < bytes.Length && System.Text.Encoding.ASCII.GetString(bytes, data, 4) != "data") data += 8 + BitConverter.ToInt32(bytes, data + 4);
        var peak = 0;
        for (var i = data + 8; i + 1 < bytes.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(bytes, i)));
        return peak / (double)short.MaxValue;
    }

    /// <summary>Black text on white, rendered by WPF.</summary>
    public static void WriteTextImage(string path, string text)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new System.Windows.Rect(0, 0, 1000, 200));
            var formatted = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 64, System.Windows.Media.Brushes.Black, 1.0);
            dc.DrawText(formatted, new System.Windows.Point(40, 50));
        }
        var bitmap = new RenderTargetBitmap(1000, 200, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    public static void WriteNoiseJpeg(string path, int width, int height)
    {
        var random = new Random(7);
        var pixels = new byte[width * height * 3];
        random.NextBytes(pixels);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
        var encoder = new JpegBitmapEncoder { QualityLevel = 98 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>Decodes an image file; returns (format, width, height).</summary>
    public static (string Format, int Width, int Height) Image(string path)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        var format = decoder switch
        {
            JpegBitmapDecoder => "jpg",
            PngBitmapDecoder => "png",
            BmpBitmapDecoder => "bmp",
            TiffBitmapDecoder => "tiff",
            GifBitmapDecoder => "gif",
            IconBitmapDecoder => "ico",
            _ => decoder.GetType().Name,
        };
        return (format, frame.PixelWidth, frame.PixelHeight);
    }

    public static void Screenshot(string path)
    {
        var bounds = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var bitmap = new System.Drawing.Bitmap(bounds.Width, bounds.Height);
        using (var g = System.Drawing.Graphics.FromImage(bitmap)) g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}
