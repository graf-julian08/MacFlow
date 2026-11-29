using System.Globalization;
using System.Text.Json;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;

namespace WinFlow.Engines;

/// <summary>Streams of a media file, read with ffprobe.</summary>
public sealed record MediaInfo(double Duration, string? VideoCodec, int Width, int Height, string? AudioCodec, int Channels, int SampleRate, string? SampleFormat, double FrameRate);

/// <summary>
/// Audio and video through FFmpeg. Streams are copied without re-encoding
/// when the target container accepts them (lossless and fast); otherwise
/// they are encoded with good defaults. Results are checked with ffprobe:
/// streams, codecs and duration must match.
/// </summary>
public sealed class MediaEngine : IConverter
{
    private static string? Ffmpeg => ExternalTool.Find("ffmpeg");
    private static string? Ffprobe => ExternalTool.Find("ffprobe");

    public string Name => "FFmpeg";

    public static readonly string[] VideoSources = ["mp4", "mov", "m4v", "mkv", "webm", "avi", "wmv", "mpeg", "3gp", "ts", "flv"];
    public static readonly string[] AudioSources = ["mp3", "m4a", "aac", "wav", "flac", "aiff", "caf", "ogg", "opus", "wma", "mka", "ac3"];

    private static readonly string[] VideoTargets = ["mp4", "mov", "m4v", "mkv", "webm", "gif", "m4a", "mp3"];
    private static readonly string[] AudioTargets = ["mp3", "m4a", "wav", "flac", "aiff", "opus", "ogg", "caf"];

    /// <summary>Encoder each target needs (checked against "ffmpeg -encoders").</summary>
    private static readonly Dictionary<string, string[]> Needs = new()
    {
        ["mp4"] = ["libx264", "aac"], ["mov"] = ["libx264", "aac"], ["m4v"] = ["libx264", "aac"], ["mkv"] = ["libx264", "aac"],
        ["webm"] = ["libvpx-vp9", "libopus"], ["gif"] = ["gif"], ["m4a"] = ["aac"], ["mp3"] = ["libmp3lame"],
        ["wav"] = ["pcm_s16le"], ["flac"] = ["flac"], ["aiff"] = ["pcm_s16be"], ["opus"] = ["libopus"], ["ogg"] = ["libvorbis"], ["caf"] = ["pcm_s16le"],
    };

    public IReadOnlyList<ConversionRoute> Routes { get; }
    public IReadOnlySet<string> Encoders { get; }

    public MediaEngine()
    {
        Encoders = DetectEncoders();
        var routes = new List<ConversionRoute>();
        if (Ffmpeg is not null && Ffprobe is not null)
        {
            foreach (var from in VideoSources)
                foreach (var to in VideoTargets.Where(t => t != from && Available(t)))
                    routes.Add(Route(from, to, video: true));
            foreach (var from in AudioSources)
                foreach (var to in AudioTargets.Where(t => t != from && Available(t)))
                    routes.Add(Route(from, to, video: false));
        }
        Routes = routes;
    }

    private bool Available(string target) => Needs[target].All(Encoders.Contains);

    private static HashSet<string> DetectEncoders()
    {
        if (Ffmpeg is not { } ffmpeg) return [];
        try
        {
            var r = ExternalTool.RunAsync(ffmpeg, ["-hide_banner", "-encoders"], CancellationToken.None).GetAwaiter().GetResult();
            return r.Output.Split('\n').Select(l => l.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(p => p.Length >= 2 && p[0].Length == 6).Select(p => p[1]).ToHashSet();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            return [];
        }
    }

    private static ConversionRoute Route(string from, string to, bool video)
    {
        var lossless = to is "wav" or "flac" or "aiff" or "caf";
        if (video && to == "gif") return new(from, to, SupportStatus.Limited, "FFmpeg", "Silent, 12 frames per second, at most 640 px wide, 256 colours.");
        if (video && to == "webm") return new(from, to, SupportStatus.Limited, "FFmpeg", "Re-encoded to VP9/Opus; slower and slightly lossy.");
        if (video && to is "m4a" or "mp3") return new(from, to, SupportStatus.Verified, "FFmpeg", "Audio track only.");
        if (!video && !lossless) return new(from, to, SupportStatus.Limited, "FFmpeg", "Lossy format: some quality is lost.");
        return new(from, to, SupportStatus.Verified, "FFmpeg");
    }

    // MARK: Probe

    public static async Task<MediaInfo> ProbeAsync(string path, CancellationToken ct)
    {
        var probe = Ffprobe ?? throw new InvalidOperationException("FFmpeg is not available.");
        var r = await ExternalTool.RunAsync(probe, ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", path], ct);
        if (r.ExitCode != 0) throw new InvalidDataException("The file could not be read: " + r.Error.Trim());
        using var doc = JsonDocument.Parse(r.Output);
        var root = doc.RootElement;
        double Num(JsonElement e, string name) => e.TryGetProperty(name, out var v) && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
        var streams = root.TryGetProperty("streams", out var s) ? s.EnumerateArray().ToList() : [];
        var video = streams.FirstOrDefault(x => x.GetProperty("codec_type").GetString() == "video" &&
                                                !(x.TryGetProperty("disposition", out var d) && d.TryGetProperty("attached_pic", out var ap) && ap.GetInt32() == 1));
        var audio = streams.FirstOrDefault(x => x.GetProperty("codec_type").GetString() == "audio");
        var duration = root.TryGetProperty("format", out var f) ? Num(f, "duration") : 0;
        double rate = 0;
        if (video.ValueKind == JsonValueKind.Object && video.TryGetProperty("avg_frame_rate", out var fr) && fr.GetString() is { } frs && frs.Split('/') is [var a, var b]
            && double.TryParse(a, CultureInfo.InvariantCulture, out var na) && double.TryParse(b, CultureInfo.InvariantCulture, out var nb) && nb > 0) rate = na / nb;
        return new MediaInfo(duration,
            video.ValueKind == JsonValueKind.Object ? video.GetProperty("codec_name").GetString() : null,
            video.ValueKind == JsonValueKind.Object && video.TryGetProperty("width", out var w) ? w.GetInt32() : 0,
            video.ValueKind == JsonValueKind.Object && video.TryGetProperty("height", out var h) ? h.GetInt32() : 0,
            audio.ValueKind == JsonValueKind.Object ? audio.GetProperty("codec_name").GetString() : null,
            audio.ValueKind == JsonValueKind.Object && audio.TryGetProperty("channels", out var c) ? c.GetInt32() : 0,
            audio.ValueKind == JsonValueKind.Object ? (int)Num(audio, "sample_rate") : 0,
            audio.ValueKind == JsonValueKind.Object && audio.TryGetProperty("sample_fmt", out var sf) ? sf.GetString() : null,
            rate);
    }

    // MARK: Convert

    public async Task<ConversionOutput> ConvertAsync(ClassifiedFile file, ConversionRoute route, ConversionOptions options,
                                                     IProgress<double>? progress, CancellationToken cancellation)
    {
        var info = await ProbeAsync(file.Path, cancellation);
        var isVideoTarget = route.To is "mp4" or "mov" or "m4v" or "mkv" or "webm" or "gif";
        if (isVideoTarget && info.VideoCodec is null) throw new InvalidDataException("The file has no video track.");
        if (route.To != "gif" && !isVideoTarget && info.AudioCodec is null) throw new InvalidDataException("The file has no audio track.");
        var args = Arguments(info, route.To);
        var path = await SafeOutput.PublishAsync(ConversionCatalog.OutputDirectory(file, options), OutputPaths.BaseName(file.Path), FormatRegistry.Require(route.To).PrimaryExtension,
            (temp, ct) => RunFfmpeg(file.Path, temp, args, Muxer(route.To), info.Duration, progress, ct),
            (temp, ct) => VerifyAsync(temp, route.To, info, ct),
            cancellation);
        return new ConversionOutput([path], route.Note);
    }

    private static string Muxer(string to) => to switch
    {
        "mp4" => "mp4", "mov" => "mov", "m4v" => "ipod", "mkv" => "matroska", "webm" => "webm", "gif" => "gif",
        "m4a" => "ipod", "mp3" => "mp3", "wav" => "wav", "flac" => "flac", "aiff" => "aiff", "opus" => "opus", "ogg" => "ogg", "caf" => "caf",
        _ => throw new NotSupportedException(to),
    };

    /// <summary>Codec arguments; streams are copied when the container accepts them.</summary>
    internal static List<string> Arguments(MediaInfo info, string to)
    {
        var a = new List<string>();
        switch (to)
        {
            case "mp4":
            case "mov":
            case "m4v":
            case "mkv":
            {
                var copyVideo = info.VideoCodec is "h264" or "hevc" || (to == "mkv" && info.VideoCodec is "vp9" or "av1" or "mpeg4");
                a.AddRange(["-map", "0:v:0", "-map", "0:a:0?"]);
                a.AddRange(copyVideo ? ["-c:v", "copy"] : ["-c:v", "libx264", "-preset", "medium", "-crf", "20", "-pix_fmt", "yuv420p"]);
                if (copyVideo && info.VideoCodec == "hevc" && to != "mkv") a.AddRange(["-tag:v", "hvc1"]);
                var copyAudio = info.AudioCodec is "aac" || (to == "mkv" && info.AudioCodec is "mp3" or "opus" or "flac" or "ac3" or "vorbis");
                a.AddRange(copyAudio ? ["-c:a", "copy"] : ["-c:a", "aac", "-b:a", "192k"]);
                if (to != "mkv") a.AddRange(["-movflags", "+faststart"]);
                break;
            }
            case "webm":
                a.AddRange(["-map", "0:v:0", "-map", "0:a:0?", "-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0", "-row-mt", "1", "-deadline", "good", "-cpu-used", "4",
                            "-pix_fmt", "yuv420p", "-c:a", "libopus", "-b:a", "128k"]);
                break;
            case "gif":
                a.AddRange(["-filter_complex",
                            "[0:v:0]fps=12,scale='min(640,iw)':-2:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=sierra2_4a[gif]",
                            "-map", "[gif]", "-an", "-loop", "0"]);
                break;
            case "m4a":
                a.AddRange(["-map", "0:a:0", "-vn"]);
                a.AddRange(info.AudioCodec == "aac" ? ["-c:a", "copy"] : ["-c:a", "aac", "-b:a", "192k"]);
                a.AddRange(["-movflags", "+faststart"]);
                break;
            case "mp3":
                a.AddRange(["-map", "0:a:0", "-vn"]);
                a.AddRange(info.AudioCodec == "mp3" ? ["-c:a", "copy"] : ["-c:a", "libmp3lame", "-q:a", "2"]);
                break;
            case "wav":
            case "caf":
                a.AddRange(["-map", "0:a:0", "-vn", "-c:a", HighBitDepth(info) ? "pcm_s24le" : "pcm_s16le"]);
                break;
            case "aiff":
                a.AddRange(["-map", "0:a:0", "-vn", "-c:a", HighBitDepth(info) ? "pcm_s24be" : "pcm_s16be"]);
                break;
            case "flac":
                a.AddRange(["-map", "0:a:0", "-vn", "-c:a", "flac", "-compression_level", "8"]);
                break;
            case "opus":
                a.AddRange(["-map", "0:a:0", "-vn", "-c:a", "libopus", "-b:a", "160k"]);
                if (info.SampleRate is not (48000 or 24000 or 16000 or 12000 or 8000)) a.AddRange(["-ar", "48000"]);
                break;
            case "ogg":
                a.AddRange(["-map", "0:a:0", "-vn", "-c:a", "libvorbis", "-q:a", "6"]);
                break;
            default:
                throw new NotSupportedException(to);
        }
        // Keep tags (title, artist, …) where the container can hold them.
        if (to != "gif") a.AddRange(["-map_metadata", "0"]);
        return a;
    }

    /// <summary>Lossless sources with more than 16 bits stay at 24 bits.</summary>
    private static bool HighBitDepth(MediaInfo info) => info.SampleFormat is "s32" or "s32p" or "flt" or "fltp" or "dbl" or "dblp" && info.AudioCodec is "pcm_s24le" or "pcm_s24be" or "pcm_s32le" or "flac" or "alac" or "pcm_f32le";

    internal static async Task RunFfmpeg(string input, string output, IEnumerable<string> args, string muxer, double duration,
                                         IProgress<double>? progress, CancellationToken ct)
    {
        var ffmpeg = Ffmpeg ?? throw new InvalidOperationException("FFmpeg is not available.");
        var all = new List<string> { "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-progress", "pipe:2", "-i", input };
        all.AddRange(args);
        all.AddRange(["-f", muxer, output]);
        var r = await ExternalTool.RunAsync(ffmpeg, all, ct, line =>
        {
            if (progress is null || duration <= 0 || !line.StartsWith("out_time_us=", StringComparison.Ordinal)) return;
            if (long.TryParse(line.AsSpan(12), out var us)) progress.Report(Math.Clamp(us / 1e6 / duration, 0, 1));
        });
        if (r.ExitCode != 0)
        {
            var message = r.Error.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && !l.Contains('=')) ?? "unknown error";
            throw new IOException("FFmpeg failed: " + message);
        }
    }

    /// <summary>The result must have the right streams, codecs and duration.</summary>
    private static async Task<string?> VerifyAsync(string path, string to, MediaInfo source, CancellationToken ct)
    {
        MediaInfo result;
        try { result = await ProbeAsync(path, ct); }
        catch (InvalidDataException e) { return e.Message; }
        var videoTarget = to is "mp4" or "mov" or "m4v" or "mkv" or "webm" or "gif";
        if (videoTarget && result.VideoCodec is null) return "The result has no video.";
        if (to != "gif" && source.AudioCodec is not null && result.AudioCodec is null) return "The result lost its audio.";
        if (videoTarget && to != "gif" && (result.Width != source.Width || result.Height != source.Height))
            return $"The result is {result.Width}×{result.Height} instead of {source.Width}×{source.Height}.";
        var expected = to switch { "webm" => "vp9", "gif" => "gif", _ => null };
        if (expected is not null && result.VideoCodec != expected) return $"The result uses {result.VideoCodec} instead of {expected}.";
        if (source.Duration > 0 && result.Duration > 0 && Math.Abs(result.Duration - source.Duration) > Math.Max(0.6, source.Duration * 0.02))
            return $"The result lasts {result.Duration:0.0} s instead of {source.Duration:0.0} s.";
        return null;
    }
}
