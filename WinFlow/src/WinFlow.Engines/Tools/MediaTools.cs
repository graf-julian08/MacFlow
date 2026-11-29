using System.Globalization;
using WinFlow.Core.Files;

namespace WinFlow.Engines.Tools;

/// <summary>
/// Video and audio tools on FFmpeg (MacFlow's ⌘ menu for media). Results
/// keep the source container when FFmpeg can write it, are new files
/// ("Clip-trimmed.mp4") and are checked with ffprobe before publishing.
/// </summary>
public static class MediaTools
{
    private static readonly HashSet<string> VideoContainers = ["mp4", "mov", "m4v", "mkv", "webm"];
    private static readonly HashSet<string> AudioContainers = ["mp3", "m4a", "wav", "flac", "aiff", "ogg", "opus"];

    private static string Inv(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Container and encoder arguments for a re-encoded result.</summary>
    private static (string Ext, string Muxer, string[] Video, string[] Audio) Target(ClassifiedFile file, bool video)
    {
        var id = file.Format?.Id ?? "";
        if (video)
        {
            var ext = VideoContainers.Contains(id) ? id : "mp4";
            return ext == "webm"
                ? ("webm", "webm", ["-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0", "-row-mt", "1", "-deadline", "good", "-cpu-used", "4"], ["-c:a", "libopus", "-b:a", "128k"])
                : (ext, ext switch { "m4v" => "ipod", "mkv" => "matroska", _ => ext },
                   ["-c:v", "libx264", "-preset", "medium", "-crf", "20", "-pix_fmt", "yuv420p"], ["-c:a", "aac", "-b:a", "192k"]);
        }
        var a = AudioContainers.Contains(id) ? id : "m4a";
        string[] codec = a switch
        {
            "mp3" => ["-c:a", "libmp3lame", "-q:a", "2"], "wav" => ["-c:a", "pcm_s16le"], "flac" => ["-c:a", "flac"], "aiff" => ["-c:a", "pcm_s16be"],
            "ogg" => ["-c:a", "libvorbis", "-q:a", "6"], "opus" => ["-c:a", "libopus", "-b:a", "160k"], _ => ["-c:a", "aac", "-b:a", "192k"],
        };
        return (a, a == "m4a" ? "ipod" : a, [], codec);
    }

    /// <summary>Runs FFmpeg into a verified new file.</summary>
    private static async Task<string> Run(ClassifiedFile file, string suffix, string ext, string muxer, List<string> args, double expectedDuration,
                                          Func<MediaInfo, string?> check, IProgress<double>? progress, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(file.Path))!;
        return await SafeOutput.PublishAsync(dir, OutputPaths.BaseName(file.Path) + "-" + suffix, ext,
            (temp, c) => MediaEngine.RunFfmpeg(file.Path, temp, args, muxer, expectedDuration, progress, c),
            async (temp, c) =>
            {
                MediaInfo info;
                try { info = await MediaEngine.ProbeAsync(temp, c); }
                catch (InvalidDataException e) { return e.Message; }
                if (expectedDuration > 0 && info.Duration > 0 && Math.Abs(info.Duration - expectedDuration) > Math.Max(0.6, expectedDuration * 0.03))
                    return $"The result lasts {info.Duration:0.0} s instead of {expectedDuration:0.0} s.";
                return check(info);
            }, ct);
    }

    // MARK: Video

    public static async Task<string> CompressVideoAsync(ClassifiedFile file, int crf, int? maxHeight, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var info = await MediaEngine.ProbeAsync(file.Path, ct);
        if (info.VideoCodec is null) throw new InvalidDataException("The file has no video.");
        var args = new List<string> { "-map", "0:v:0", "-map", "0:a:0?", "-c:v", "libx264", "-preset", "slow", "-crf", crf.ToString(CultureInfo.InvariantCulture), "-pix_fmt", "yuv420p" };
        var height = info.Height;
        if (maxHeight is { } h && info.Height > h) { args.AddRange(["-vf", $"scale=-2:{h}"]); height = h; }
        args.AddRange(["-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart", "-map_metadata", "0"]);
        return await Run(file, "compressed", "mp4", "mp4", args, info.Duration,
            r => r.Height == height ? null : $"The result is {r.Height} px high instead of {height}.", progress, ct);
    }

    public static async Task<string> TrimAsync(ClassifiedFile file, double start, double end, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var info = await MediaEngine.ProbeAsync(file.Path, ct);
        if (start < 0 || end <= start || end > info.Duration + 0.05) throw new ArgumentOutOfRangeException(nameof(start), $"Choose a range within 0–{info.Duration:0.0} s.");
        var video = info.VideoCodec is not null;
        var (ext, muxer, v, a) = Target(file, video);
        // Accurate cuts: decode from the exact start (output seeking), re-encode.
        var args = new List<string> { "-ss", Inv(start), "-to", Inv(end) };
        if (video) args.AddRange(["-map", "0:v:0", "-map", "0:a:0?", .. v]);
        else args.AddRange(["-map", "0:a:0", "-vn"]);
        if (info.AudioCodec is not null) args.AddRange(a);
        args.AddRange(["-map_metadata", "0"]);
        return await Run(file, "trimmed", ext, muxer, args, end - start, _ => null, progress, ct);
    }

    public static async Task<string> RotateVideoAsync(ClassifiedFile file, int degrees, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var info = await MediaEngine.ProbeAsync(file.Path, ct);
        if (info.VideoCodec is null) throw new InvalidDataException("The file has no video.");
        var filter = degrees switch { 90 => "transpose=1", 270 => "transpose=2", 180 => "transpose=1,transpose=1", _ => throw new ArgumentOutOfRangeException(nameof(degrees)) };
        var (ext, muxer, v, a) = Target(file, true);
        List<string> args = ["-map", "0:v:0", "-map", "0:a:0?", "-vf", filter, .. v, "-c:a", "copy", "-map_metadata", "0"];
        if (ext == "webm") args[^3] = "copy";
        var swapped = degrees != 180;
        return await Run(file, "rotated", ext, muxer, args, info.Duration,
            r => (swapped ? (r.Width, r.Height) == (info.Height, info.Width) : (r.Width, r.Height) == (info.Width, info.Height)) ? null : "The result has the wrong size.",
            progress, ct);
    }

    public static async Task<string> MuteAsync(ClassifiedFile file, CancellationToken ct = default)
    {
        var info = await MediaEngine.ProbeAsync(file.Path, ct);
        if (info.VideoCodec is null) throw new InvalidDataException("The file has no video.");
        var id = file.Format?.Id ?? "mp4";
        var ext = VideoContainers.Contains(id) ? id : "mkv";
        var muxer = ext switch { "m4v" => "ipod", "mkv" => "matroska", _ => ext };
        return await Run(file, "muted", ext, muxer, ["-map", "0:v:0", "-c:v", "copy", "-an", "-map_metadata", "0"], info.Duration,
            r => r.AudioCodec is null ? null : "The result still has audio.", null, ct);
    }

    public static async Task<string> SnapshotAsync(ClassifiedFile file, double time, CancellationToken ct = default)
    {
        var info = await MediaEngine.ProbeAsync(file.Path, ct);
        if (info.VideoCodec is null) throw new InvalidDataException("The file has no video.");
        if (time < 0 || time > info.Duration) throw new ArgumentOutOfRangeException(nameof(time), $"Choose a time within 0–{info.Duration:0.0} s.");
        var dir = Path.GetDirectoryName(Path.GetFullPath(file.Path))!;
        return await SafeOutput.PublishAsync(dir, $"{OutputPaths.BaseName(file.Path)}-{time:0.0}s".Replace(',', '.'), "png",
            (temp, c) => MediaEngine.RunFfmpeg(file.Path, temp, ["-ss", Inv(time), "-frames:v", "1", "-c:v", "png", "-update", "1"], "image2", 0, null, c),
            (temp, _) => Task.FromResult(ImageTools.Verify(temp, ImageMagick.MagickFormat.Png, info.Width, info.Height)), ct);
    }

    public static async Task<string> SpeedAsync(ClassifiedFile file, double factor, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (factor < 0.25 || factor > 4) throw new ArgumentOutOfRangeException(nameof(factor), "Choose a speed between 0.25× and 4×.");
        var info = await MediaEngine.ProbeAsync(file.Path, ct);
        var video = info.VideoCodec is not null;
        var (ext, muxer, v, a) = Target(file, video);
        var args = new List<string>();
        if (video) args.AddRange(["-map", "0:v:0", "-map", "0:a:0?", "-filter:v", $"setpts=PTS/{Inv(factor)}", .. v]);
        else args.AddRange(["-map", "0:a:0", "-vn"]);
        if (info.AudioCodec is not null) args.AddRange(["-filter:a", Atempo(factor), .. a]);
        return await Run(file, $"{factor:0.##}x".Replace(',', '.'), ext, muxer, args, info.Duration / factor, _ => null, progress, ct);
    }

    /// <summary>atempo accepts 0.5–2 per stage; chain stages for larger factors.</summary>
    internal static string Atempo(double factor)
    {
        var stages = new List<string>();
        while (factor > 2) { stages.Add("atempo=2"); factor /= 2; }
        while (factor < 0.5) { stages.Add("atempo=0.5"); factor /= 0.5; }
        stages.Add("atempo=" + Inv(factor));
        return string.Join(",", stages);
    }

    public static async Task<string> ResizeVideoAsync(ClassifiedFile file, int height, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var info = await MediaEngine.ProbeAsync(file.Path, ct);
        if (info.VideoCodec is null) throw new InvalidDataException("The file has no video.");
        var (ext, muxer, v, a) = Target(file, true);
        List<string> args = ["-map", "0:v:0", "-map", "0:a:0?", "-vf", $"scale=-2:{height}:flags=lanczos", .. v, .. a, "-map_metadata", "0"];
        return await Run(file, $"{height}p", ext, muxer, args, info.Duration, r => r.Height == height ? null : $"The result is {r.Height} px high.", progress, ct);
    }

    // MARK: Audio

    private static async Task<string> AudioFilter(ClassifiedFile file, string suffix, string filter, double? duration, IProgress<double>? progress, CancellationToken ct,
                                                  Func<MediaInfo, string?>? check = null, string[]? extra = null)
    {
        var info = await MediaEngine.ProbeAsync(file.Path, ct);
        if (info.AudioCodec is null) throw new InvalidDataException("The file has no audio.");
        var video = info.VideoCodec is not null;
        var (ext, muxer, _, a) = Target(file, video);
        var args = new List<string>();
        if (video) args.AddRange(["-map", "0:v:0", "-c:v", "copy"]);
        args.AddRange(["-map", "0:a:0", "-af", filter, .. a, .. extra ?? [], "-map_metadata", "0"]);
        return await Run(file, suffix, ext, muxer, args, duration ?? info.Duration, check ?? (_ => null), progress, ct);
    }

    public static Task<string> VolumeAsync(ClassifiedFile file, double decibels, IProgress<double>? progress = null, CancellationToken ct = default) =>
        AudioFilter(file, "volume", $"volume={Inv(decibels)}dB", null, progress, ct);

    /// <summary>EBU R128 loudness normalisation to −16 LUFS (streaming level).</summary>
    public static Task<string> NormalizeAsync(ClassifiedFile file, IProgress<double>? progress = null, CancellationToken ct = default) =>
        AudioFilter(file, "normalized", "loudnorm=I=-16:TP=-1.5:LRA=11", null, progress, ct);

    public static async Task<string> FadeAsync(ClassifiedFile file, double fadeIn, double fadeOut, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var info = await MediaEngine.ProbeAsync(file.Path, ct);
        if (fadeIn < 0 || fadeOut < 0 || fadeIn + fadeOut > info.Duration) throw new ArgumentOutOfRangeException(nameof(fadeIn), "The fades are longer than the file.");
        var filters = new List<string>();
        if (fadeIn > 0) filters.Add($"afade=t=in:st=0:d={Inv(fadeIn)}");
        if (fadeOut > 0) filters.Add($"afade=t=out:st={Inv(info.Duration - fadeOut)}:d={Inv(fadeOut)}");
        if (filters.Count == 0) throw new ArgumentOutOfRangeException(nameof(fadeIn), "Choose a fade-in or fade-out length.");
        return await AudioFilter(file, "faded", string.Join(",", filters), null, progress, ct);
    }

    /// <summary>Removes pauses longer than <paramref name="minSilence"/> seconds below −50 dB.</summary>
    public static Task<string> RemoveSilenceAsync(ClassifiedFile file, double minSilence = 0.5, IProgress<double>? progress = null, CancellationToken ct = default) =>
        AudioFilter(file, "no silence",
            $"silenceremove=start_periods=1:start_threshold=-50dB:stop_periods=-1:stop_duration={Inv(minSilence)}:stop_threshold=-50dB",
            0, progress, ct, r => r.Duration > 0 ? null : "Nothing but silence was found.");

    public static Task<string> ChannelsAsync(ClassifiedFile file, int channels, IProgress<double>? progress = null, CancellationToken ct = default) =>
        AudioFilter(file, channels == 1 ? "mono" : "stereo", "anull", null, progress, ct,
            r => r.Channels == channels ? null : $"The result has {r.Channels} channels.", ["-ac", channels.ToString(CultureInfo.InvariantCulture)]);

    public static async Task<string> CompressAudioAsync(ClassifiedFile file, int kbps, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var info = await MediaEngine.ProbeAsync(file.Path, ct);
        if (info.AudioCodec is null) throw new InvalidDataException("The file has no audio.");
        var mp3 = file.Format?.Id == "mp3";
        var args = new List<string> { "-map", "0:a:0", "-vn", "-c:a", mp3 ? "libmp3lame" : "aac", "-b:a", $"{kbps}k", "-map_metadata", "0" };
        return await Run(file, "compressed", mp3 ? "mp3" : "m4a", mp3 ? "mp3" : "ipod", args, info.Duration, _ => null, progress, ct);
    }
}
