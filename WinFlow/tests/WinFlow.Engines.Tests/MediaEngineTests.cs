using System.Security.Cryptography;
using ImageMagick;
using WinFlow.Core.Files;
using Xunit;
using Xunit.Abstractions;

namespace WinFlow.Engines.Tests;

/// <summary>Real media files made with FFmpeg's test sources (red | blue video, 1 kHz stereo tone).</summary>
public sealed class MediaFixtures : IDisposable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("wf-media-fx-").FullName;
    private readonly Dictionary<string, string> made = [];
    public void Dispose() => TestDirectory.Delete(Dir);

    private static readonly Dictionary<string, (string Muxer, string[] Codecs, bool Video)> Specs = new()
    {
        ["mp4"] = ("mp4", ["-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac"], true),
        ["mov"] = ("mov", ["-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac"], true),
        ["m4v"] = ("mp4", ["-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac"], true),
        ["mkv"] = ("matroska", ["-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "libopus"], true),
        ["webm"] = ("webm", ["-c:v", "libvpx-vp9", "-deadline", "realtime", "-c:a", "libopus"], true),
        ["avi"] = ("avi", ["-c:v", "mpeg4", "-q:v", "3", "-c:a", "libmp3lame"], true),
        ["wmv"] = ("asf", ["-c:v", "wmv2", "-q:v", "3", "-c:a", "wmav2"], true),
        ["mpeg"] = ("mpeg", ["-c:v", "mpeg2video", "-q:v", "3", "-c:a", "mp2"], true),
        ["3gp"] = ("3gp", ["-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-ar", "16000", "-ac", "1"], true),
        ["ts"] = ("mpegts", ["-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac"], true),
        ["flv"] = ("flv", ["-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac"], true),
        ["mp3"] = ("mp3", ["-c:a", "libmp3lame"], false),
        ["m4a"] = ("ipod", ["-c:a", "aac"], false),
        ["aac"] = ("adts", ["-c:a", "aac"], false),
        ["wav"] = ("wav", ["-c:a", "pcm_s16le"], false),
        ["flac"] = ("flac", ["-c:a", "flac"], false),
        ["aiff"] = ("aiff", ["-c:a", "pcm_s16be"], false),
        ["caf"] = ("caf", ["-c:a", "pcm_s16le"], false),
        ["ogg"] = ("ogg", ["-c:a", "vorbis", "-strict", "-2", "-ac", "2"], false),
        ["opus"] = ("opus", ["-c:a", "libopus"], false),
        ["wma"] = ("asf", ["-c:a", "wmav2"], false),
        ["mka"] = ("matroska", ["-c:a", "flac"], false),
        ["ac3"] = ("ac3", ["-c:a", "ac3"], false),
    };

    public string Get(string format)
    {
        lock (made)
        {
            if (made.TryGetValue(format, out var existing)) return existing;
            var (muxer, codecs, video) = Specs[format];
            var ext = WinFlow.Core.Formats.FormatRegistry.Require(format).PrimaryExtension;
            var path = Path.Combine(Dir, $"clip {format}.{ext}");
            var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y" };
            if (video)
                args.AddRange(["-f", "lavfi", "-i", "color=c=red:s=160x240:d=1:r=25[l];color=c=blue:s=160x240:d=1:r=25[r];[l][r]hstack"]);
            args.AddRange(["-f", "lavfi", "-i", "sine=frequency=1000:sample_rate=44100:duration=1"]);
            if (!video || format != "3gp") args.AddRange(["-ac", "2"]);
            args.AddRange(codecs);
            args.AddRange(["-t", "1", "-f", muxer, path]);
            var r = ExternalTool.RunAsync(ExternalTool.Find("ffmpeg")!, args, default).GetAwaiter().GetResult();
            if (r.ExitCode != 0) throw new InvalidOperationException($"fixture {format}: {r.Error}");
            made[format] = path;
            return path;
        }
    }
}

public class MediaEngineTests(MediaFixtures fixtures, ITestOutputHelper output) : IClassFixture<MediaFixtures>, IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-media-").FullName;
    private static readonly MediaEngine Engine = new();
    public void Dispose() => TestDirectory.Delete(dir);

    public static IEnumerable<object[]> Routes() => Engine.Routes.Select(r => new object[] { r.From, r.To });

    [Fact]
    public void EngineOffersRoutes() => Assert.True(Engine.Routes.Count > 100, $"only {Engine.Routes.Count} routes — is FFmpeg installed?");

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task EveryRouteHasTheRightStreamsAndContent(string from, string to)
    {
        var source = Path.Combine(dir, Path.GetFileName(fixtures.Get(from)));
        File.Copy(fixtures.Get(from), source);
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source)));
        var file = FileClassifier.Classify(source);
        Assert.Equal(from, file.Format!.Id);
        var route = Engine.Routes.Single(r => r.From == from && r.To == to);
        var progress = new List<double>();
        var result = Assert.Single((await Engine.ConvertAsync(file, route, ConversionOptions.Default, new Progress<double>(progress.Add), default)).Files);
        Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))));
        Assert.Equal(to, FileClassifier.Classify(result).Format!.Id);
        var info = await MediaEngine.ProbeAsync(result, default);
        Assert.InRange(info.Duration, 0.8, 1.3);
        var videoTarget = to is "mp4" or "mov" or "m4v" or "mkv" or "webm" or "gif";
        if (videoTarget)
        {
            Assert.Equal((320, 240), (info.Width, info.Height));
            await AssertRedBlue(result);
        }
        if (to != "gif") Assert.NotNull(info.AudioCodec);
        if (to is "wav" or "flac" or "aiff" or "caf" && from is "wav" or "flac" or "aiff" or "caf" or "mka")
            Assert.Equal(await Pcm(source), await Pcm(result));     // lossless: sample-exact
        output.WriteLine($"{from} → {to}: {info.VideoCodec ?? "-"} {info.AudioCodec ?? "-"} {info.Duration:0.00}s [{route.Status}]");
    }

    /// <summary>First frame: red on the left, blue on the right.</summary>
    private async Task AssertRedBlue(string video)
    {
        var png = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".png");
        var r = await ExternalTool.RunAsync(ExternalTool.Find("ffmpeg")!, ["-hide_banner", "-loglevel", "error", "-i", video, "-frames:v", "1", png], default);
        Assert.True(r.ExitCode == 0, r.Error);
        using var image = new MagickImage(png);
        using var pixels = image.GetPixels();
        var left = pixels.GetPixel(40, 120).ToColor()!;
        var right = pixels.GetPixel(280, 120).ToColor()!;
        Assert.True(left.R > 170 && left.B < 90, $"left {left}");
        Assert.True(right.B > 170 && right.R < 90, $"right {right}");
    }

    /// <summary>Decoded audio as 16-bit PCM, hashed.</summary>
    private static async Task<string> Pcm(string path)
    {
        var raw = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".raw");
        try
        {
            var r = await ExternalTool.RunAsync(ExternalTool.Find("ffmpeg")!, ["-hide_banner", "-loglevel", "error", "-i", path, "-map", "0:a:0", "-f", "s16le", "-ac", "2", raw], default);
            Assert.True(r.ExitCode == 0, r.Error);
            return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(raw)));
        }
        finally { File.Delete(raw); }
    }

    [Fact]
    public async Task AudioFileToVideoTargetIsNotOffered()
    {
        Assert.DoesNotContain(Engine.Routes, r => r.From == "mp3" && r.To == "mp4");
        await Task.CompletedTask;
    }

    [Fact]
    public async Task CancellationStopsFfmpegAndLeavesNothing()
    {
        var source = Path.Combine(dir, "long.mp4");
        var r = await ExternalTool.RunAsync(ExternalTool.Find("ffmpeg")!, ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=s=640x480:d=30:r=30",
            "-c:v", "libx264", "-preset", "ultrafast", source], default);
        Assert.True(r.ExitCode == 0, r.Error);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
        var route = Engine.Routes.Single(x => x.From == "mp4" && x.To == "webm");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Engine.ConvertAsync(FileClassifier.Classify(source), route, ConversionOptions.Default, null, cts.Token));
        Assert.Single(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task CorruptMediaFailsCleanly()
    {
        var bad = Path.Combine(dir, "broken.mp4");
        File.WriteAllBytes(bad, [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m', 1, 2, 3]);
        var route = Engine.Routes.Single(x => x.From == "mp4" && x.To == "mov");
        await Assert.ThrowsAnyAsync<Exception>(() => Engine.ConvertAsync(FileClassifier.Classify(bad), route, ConversionOptions.Default, null, default));
        Assert.Single(Directory.GetFiles(dir));
    }
}
