using System.Globalization;
using System.Text.RegularExpressions;
using WinFlow.Core.Files;
using WinFlow.Engines.Tools;
using Xunit;

namespace WinFlow.Engines.Tests;

public class MediaToolsTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-mtools-").FullName;
    public void Dispose() => TestDirectory.Delete(dir);

    private static string Ffmpeg => ExternalTool.Find("ffmpeg") ?? throw new InvalidOperationException("FFmpeg needed");

    private async Task<ClassifiedFile> Make(string name, params string[] args)
    {
        var path = Path.Combine(dir, name);
        var r = await ExternalTool.RunAsync(Ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", .. args, path], default);
        Assert.True(r.ExitCode == 0, r.Error);
        return FileClassifier.Classify(path);
    }

    private Task<ClassifiedFile> Video(double seconds = 3) => Make("clip.mp4",
        "-f", "lavfi", "-i", $"color=c=red:s=160x240:d={seconds}:r=25[l];color=c=blue:s=160x240:d={seconds}:r=25[r];[l][r]hstack",
        "-f", "lavfi", "-i", $"sine=frequency=440:sample_rate=44100:duration={seconds}", "-ac", "2", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest");

    private Task<ClassifiedFile> Tone(double seconds = 3, double volume = 0.2) => Make("tone.wav",
        "-f", "lavfi", "-i", $"sine=frequency=440:sample_rate=44100:duration={seconds},volume={volume.ToString(CultureInfo.InvariantCulture)}", "-ac", "2", "-c:a", "pcm_s16le");

    private static async Task<double> MeanVolume(string path)
    {
        var r = await ExternalTool.RunAsync(Ffmpeg, ["-hide_banner", "-i", path, "-af", "volumedetect", "-f", "null", "-"], default);
        var m = Regex.Match(r.Error, @"mean_volume:\s*(-?[\d.]+) dB");
        Assert.True(m.Success, r.Error);
        return double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task TrimIsAccurate()
    {
        var file = await Video();
        var output = await MediaTools.TrimAsync(file, 0.5, 2.0);
        var info = await MediaEngine.ProbeAsync(output, default);
        Assert.InRange(info.Duration, 1.4, 1.62);
        Assert.Equal((320, 240), (info.Width, info.Height));
        Assert.NotNull(info.AudioCodec);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => MediaTools.TrimAsync(file, 2, 1));
    }

    [Fact]
    public async Task RotateMuteSnapshotResize()
    {
        var file = await Video();
        var rotated = await MediaEngine.ProbeAsync(await MediaTools.RotateVideoAsync(file, 90), default);
        Assert.Equal((240, 320), (rotated.Width, rotated.Height));
        var muted = await MediaEngine.ProbeAsync(await MediaTools.MuteAsync(file), default);
        Assert.Null(muted.AudioCodec);
        Assert.Equal("h264", muted.VideoCodec);
        var png = await MediaTools.SnapshotAsync(file, 1.0);
        using (var image = new ImageMagick.MagickImage(png)) Assert.Equal((320u, 240u), (image.Width, image.Height));
        var small = await MediaEngine.ProbeAsync(await MediaTools.ResizeVideoAsync(file, 120), default);
        Assert.Equal((160, 120), (small.Width, small.Height));
        var compressed = await MediaEngine.ProbeAsync(await MediaTools.CompressVideoAsync(file, 30, 120), default);
        Assert.Equal(120, compressed.Height);
    }

    [Theory]
    [InlineData(2.0, 1.5)] [InlineData(0.5, 6.0)] [InlineData(4.0, 0.75)]
    public async Task SpeedChangesTheDuration(double factor, double expected)
    {
        var info = await MediaEngine.ProbeAsync(await MediaTools.SpeedAsync(await Video(), factor), default);
        Assert.InRange(info.Duration, expected - 0.2, expected + 0.2);
        Assert.NotNull(info.AudioCodec);
    }

    [Fact]
    public void AtempoChains() => Assert.Equal("atempo=2,atempo=2", MediaTools.Atempo(4));

    [Fact]
    public async Task VolumeAndNormalize()
    {
        var quiet = await Tone(3, 0.05);
        var before = await MeanVolume(quiet.Path);
        var louder = await MeanVolume(await MediaTools.VolumeAsync(quiet, 6));
        Assert.InRange(louder - before, 5, 7);
        var normalized = await MediaTools.NormalizeAsync(quiet);
        var r = await ExternalTool.RunAsync(Ffmpeg, ["-hide_banner", "-i", normalized, "-af", "ebur128", "-f", "null", "-"], default);
        var lufs = double.Parse(Regex.Matches(r.Error, @"I:\s*(-?[\d.]+) LUFS").Last().Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.InRange(lufs, -18, -14);
    }

    [Fact]
    public async Task FadeChannelsCompress()
    {
        var tone = await Tone();
        var faded = await MediaTools.FadeAsync(tone, 1, 1);
        var start = await MeanVolume(await MediaTools.TrimAsync(FileClassifier.Classify(faded), 0, 0.3));
        var middle = await MeanVolume(await MediaTools.TrimAsync(FileClassifier.Classify(faded), 1.2, 1.8));
        Assert.True(start < middle - 6, $"fade-in not audible: {start} vs {middle}");
        var mono = await MediaEngine.ProbeAsync(await MediaTools.ChannelsAsync(tone, 1), default);
        Assert.Equal(1, mono.Channels);
        var m4a = await MediaEngine.ProbeAsync(await MediaTools.CompressAudioAsync(tone, 96), default);
        Assert.Equal("aac", m4a.AudioCodec);
    }

    [Fact]
    public async Task RemoveSilenceShortensTheFile()
    {
        var file = await Make("gaps.wav", "-f", "lavfi", "-i",
            "sine=f=440:d=1:sample_rate=44100[a];anullsrc=r=44100:cl=mono,atrim=0:1.5[s];sine=f=440:d=1:sample_rate=44100[b];[a][s][b]concat=n=3:v=0:a=1",
            "-c:a", "pcm_s16le");
        var before = (await MediaEngine.ProbeAsync(file.Path, default)).Duration;
        var after = (await MediaEngine.ProbeAsync(await MediaTools.RemoveSilenceAsync(file), default)).Duration;
        Assert.InRange(before, 3.4, 3.6);
        // The 1.5 s pause shrinks to the kept 0.5 s: about 1 s shorter.
        Assert.InRange(after, before - 1.1, before - 0.85);
    }
}
