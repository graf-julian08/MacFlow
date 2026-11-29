using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;

namespace WinFlow.Engines;

/// <summary>One subtitle cue.</summary>
public sealed record Cue(TimeSpan Start, TimeSpan End, string Text);

/// <summary>
/// Subtitles: SubRip (SRT), WebVTT, YouTube SBV, Advanced SubStation (ASS/SSA)
/// and LRC lyrics. Timing is kept exactly; styling that a target cannot
/// express is removed and the route is marked LIMITED.
/// </summary>
public sealed partial class SubtitleEngine : IConverter
{
    public string Name => "WinFlow subtitle engine";

    public IReadOnlyList<ConversionRoute> Routes { get; } =
    [
        new("srt", "vtt", SupportStatus.Verified, "subtitles"),
        new("srt", "sbv", SupportStatus.Verified, "subtitles"),
        new("srt", "txt", SupportStatus.Limited, "subtitles", "Text only, without timing."),
        new("vtt", "srt", SupportStatus.Limited, "subtitles", "Positions, styles and notes are removed."),
        new("vtt", "sbv", SupportStatus.Limited, "subtitles", "Positions, styles and notes are removed."),
        new("vtt", "txt", SupportStatus.Limited, "subtitles", "Text only, without timing."),
        new("sbv", "srt", SupportStatus.Verified, "subtitles"),
        new("sbv", "vtt", SupportStatus.Verified, "subtitles"),
        new("sbv", "txt", SupportStatus.Limited, "subtitles", "Text only, without timing."),
        new("ass", "srt", SupportStatus.Limited, "subtitles", "Styles, positions and effects are removed."),
        new("ass", "vtt", SupportStatus.Limited, "subtitles", "Styles, positions and effects are removed."),
        new("ass", "txt", SupportStatus.Limited, "subtitles", "Text only, without timing."),
        new("lrc", "srt", SupportStatus.Verified, "subtitles"),
        new("lrc", "vtt", SupportStatus.Verified, "subtitles"),
        new("lrc", "txt", SupportStatus.Limited, "subtitles", "Text only, without timing."),
    ];

    public Task<ConversionOutput> ConvertAsync(ClassifiedFile file, ConversionRoute route, ConversionOptions options,
                                               IProgress<double>? progress, CancellationToken cancellation) => Task.Run(async () =>
    {
        var cues = Parse(DataEngine.ReadText(file.Path), route.From);
        if (cues.Count == 0) throw new InvalidDataException("No subtitles were found in the file.");
        var text = Write(cues, route.To);
        var path = await SafeOutput.PublishAsync(ConversionCatalog.OutputDirectory(file, options), OutputPaths.BaseName(file.Path),
            FormatRegistry.Require(route.To).PrimaryExtension,
            (temp, _) => File.WriteAllTextAsync(temp, text, new UTF8Encoding(false)),
            (temp, _) => Task.FromResult(route.To == "txt" || Parse(File.ReadAllText(temp), route.To).Count == cues.Count ? null : "The result lost cues."),
            cancellation);
        return new ConversionOutput([path], route.Note);
    }, cancellation);

    // MARK: Parsing

    public static List<Cue> Parse(string text, string format) => format switch
    {
        "srt" => ParseBlocks(text, SrtTime()),
        "vtt" => ParseBlocks(StripVttHeader(text), VttTime()),
        "sbv" => ParseSbv(text),
        "ass" => ParseAss(text),
        "lrc" => ParseLrc(text),
        _ => throw new NotSupportedException(format),
    };

    [GeneratedRegex(@"(\d+):(\d{2}):(\d{2})[,.](\d{1,3})\s*-->\s*(\d+):(\d{2}):(\d{2})[,.](\d{1,3})")]
    private static partial Regex SrtTime();

    [GeneratedRegex(@"(?:(\d+):)?(\d{2}):(\d{2})\.(\d{3})\s*-->\s*(?:(\d+):)?(\d{2}):(\d{2})\.(\d{3})")]
    private static partial Regex VttTime();

    private static string Normalize(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('﻿');

    private static string StripVttHeader(string text)
    {
        var blocks = Normalize(text).Split("\n\n");
        // Drop the WEBVTT header and NOTE / STYLE / REGION blocks.
        return string.Join("\n\n", blocks.Where(b => !b.StartsWith("WEBVTT", StringComparison.Ordinal) && !b.StartsWith("NOTE", StringComparison.Ordinal)
                                                 && !b.StartsWith("STYLE", StringComparison.Ordinal) && !b.StartsWith("REGION", StringComparison.Ordinal)));
    }

    private static List<Cue> ParseBlocks(string text, Regex timing)
    {
        var cues = new List<Cue>();
        foreach (var block in Normalize(text).Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = block.Split('\n');
            var index = Array.FindIndex(lines, l => timing.IsMatch(l));
            if (index < 0) continue;
            var m = timing.Match(lines[index]);
            var g = m.Groups;
            TimeSpan T(int h, int mi, int s, int ms) => new TimeSpan(0, Num(g[h]), int.Parse(g[mi].Value, CultureInfo.InvariantCulture),
                int.Parse(g[s].Value, CultureInfo.InvariantCulture), Millis(g[ms].Value));
            var cueText = string.Join("\n", lines.Skip(index + 1)).Trim();
            cueText = VttTag().Replace(cueText, "");
            if (cueText.Length > 0) cues.Add(new Cue(T(1, 2, 3, 4), T(5, 6, 7, 8), WebDecode(cueText)));
        }
        return cues;
    }

    private static int Num(Group g) => g.Success && g.Value.Length > 0 ? int.Parse(g.Value, CultureInfo.InvariantCulture) : 0;
    private static int Millis(string digits) => int.Parse(digits.PadRight(3, '0')[..3], CultureInfo.InvariantCulture);

    [GeneratedRegex(@"</?(?:c|v|lang|ruby|rt|i|b|u)(?:[.\s][^>]*)?>|<\d{2}:\d{2}[^>]*>")]
    private static partial Regex VttTag();

    private static string WebDecode(string s) => s.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&nbsp;", " ").Replace("&amp;", "&");

    [GeneratedRegex(@"^(\d+):(\d{2}):(\d{2})\.(\d{3}),(\d+):(\d{2}):(\d{2})\.(\d{3})$")]
    private static partial Regex SbvTime();

    private static List<Cue> ParseSbv(string text)
    {
        var cues = new List<Cue>();
        foreach (var block in Normalize(text).Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = block.Split('\n');
            var m = SbvTime().Match(lines[0].Trim());
            if (!m.Success) continue;
            int G(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
            var body = string.Join("\n", lines.Skip(1)).Trim();
            if (body.Length > 0) cues.Add(new Cue(new TimeSpan(0, G(1), G(2), G(3), G(4)), new TimeSpan(0, G(5), G(6), G(7), G(8)), body));
        }
        return cues;
    }

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex AssOverride();

    private static List<Cue> ParseAss(string text)
    {
        var cues = new List<Cue>();
        string[]? format = null;
        var inEvents = false;
        foreach (var raw in Normalize(text).Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) { inEvents = line.Equals("[Events]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inEvents) continue;
            if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
            {
                format = line[7..].Split(',').Select(s => s.Trim()).ToArray();
                continue;
            }
            if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase) || format is null) continue;
            var fields = line[9..].Split(',', format.Length);
            if (fields.Length < format.Length) continue;
            string F(string name) => fields[Array.FindIndex(format, f => f.Equals(name, StringComparison.OrdinalIgnoreCase))].Trim();
            var body = AssOverride().Replace(F("Text"), "").Replace("\\N", "\n").Replace("\\n", "\n").Replace("\\h", " ").Trim();
            if (body.Length > 0) cues.Add(new Cue(AssTime(F("Start")), AssTime(F("End")), body));
        }
        return cues.OrderBy(c => c.Start).ToList();
    }

    private static TimeSpan AssTime(string s)
    {
        var parts = s.Split(':');
        var seconds = double.Parse(parts[2], CultureInfo.InvariantCulture);
        return new TimeSpan(0, int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture), 0)
               + TimeSpan.FromMilliseconds(Math.Round(seconds * 1000));
    }

    [GeneratedRegex(@"\[(\d+):(\d{2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex LrcTime();

    private static List<Cue> ParseLrc(string text)
    {
        var timed = new List<(TimeSpan Time, string Text)>();
        foreach (var raw in Normalize(text).Split('\n'))
        {
            var matches = LrcTime().Matches(raw);
            if (matches.Count == 0) continue;
            var lyric = LrcTime().Replace(raw, "").Trim();
            foreach (Match m in matches)
            {
                var fraction = m.Groups[3].Success ? m.Groups[3].Value : "0";
                var ms = fraction.Length == 2 ? int.Parse(fraction, CultureInfo.InvariantCulture) * 10 : Millis(fraction);
                timed.Add((new TimeSpan(0, 0, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), ms), lyric));
            }
        }
        timed.Sort((a, b) => a.Time.CompareTo(b.Time));
        var cues = new List<Cue>();
        for (var i = 0; i < timed.Count; i++)
        {
            if (timed[i].Text.Length == 0) continue;   // an empty line only ends the previous lyric
            var end = i + 1 < timed.Count ? timed[i + 1].Time : timed[i].Time + TimeSpan.FromSeconds(4);
            cues.Add(new Cue(timed[i].Time, end, timed[i].Text));
        }
        return cues;
    }

    // MARK: Writing

    public static string Write(IReadOnlyList<Cue> cues, string format)
    {
        var sb = new StringBuilder();
        switch (format)
        {
            case "srt":
                for (var i = 0; i < cues.Count; i++)
                    sb.Append(i + 1).Append('\n').Append(Time(cues[i].Start, ',')).Append(" --> ").Append(Time(cues[i].End, ','))
                      .Append('\n').Append(cues[i].Text).Append("\n\n");
                break;
            case "vtt":
                sb.Append("WEBVTT\n\n");
                foreach (var c in cues)
                    sb.Append(Time(c.Start, '.')).Append(" --> ").Append(Time(c.End, '.')).Append('\n')
                      .Append(c.Text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")).Append("\n\n");
                break;
            case "sbv":
                foreach (var c in cues)
                    sb.Append(SbvStamp(c.Start)).Append(',').Append(SbvStamp(c.End)).Append('\n').Append(c.Text).Append("\n\n");
                break;
            case "txt":
                foreach (var c in cues) sb.Append(c.Text).Append('\n');
                break;
            default:
                throw new NotSupportedException(format);
        }
        return sb.ToString();
    }

    private static string Time(TimeSpan t, char separator) =>
        $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}{separator}{t.Milliseconds:000}";

    private static string SbvStamp(TimeSpan t) => $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";

    /// <summary>Shifts every cue (the "Shift Timing" tool); cues never start before zero.</summary>
    public static List<Cue> Shift(IEnumerable<Cue> cues, TimeSpan offset) =>
        cues.Select(c => new Cue(Max(c.Start + offset), Max(c.End + offset), c.Text)).Where(c => c.End > TimeSpan.Zero).ToList();

    private static TimeSpan Max(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;
}
