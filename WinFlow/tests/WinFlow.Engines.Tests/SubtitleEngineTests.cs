using WinFlow.Core.Files;
using Xunit;

namespace WinFlow.Engines.Tests;

public class SubtitleEngineTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-subs-").FullName;
    private static readonly SubtitleEngine Engine = new();
    public void Dispose() => Directory.Delete(dir, recursive: true);

    private static readonly Dictionary<string, string> Samples = new()
    {
        ["srt"] = "1\r\n00:00:01,000 --> 00:00:02,500\r\nHallo Welt\r\n\r\n2\r\n00:01:05,250 --> 00:01:07,000\r\nZweite Zeile\r\nmit <i>Größe</i> & mehr\r\n\r\n",
        ["vtt"] = "WEBVTT\n\nNOTE comment\n\n00:00:01.000 --> 00:00:02.500 align:start\nHallo Welt\n\nid2\n01:05.250 --> 01:07.000\n<v Anna>Zweite Zeile</v>\nmit &amp; mehr\n\n",
        ["sbv"] = "0:00:01.000,0:00:02.500\nHallo Welt\n\n0:01:05.250,0:01:07.000\nZweite Zeile\n\n",
        ["ass"] = "[Script Info]\nTitle: x\n\n[V4+ Styles]\nFormat: Name, Fontname\nStyle: Default,Arial\n\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:00:01.00,0:00:02.50,Default,,0,0,0,,{\\b1}Hallo{\\b0} Welt\nDialogue: 0,0:01:05.25,0:01:07.00,Default,,0,0,0,,Zweite Zeile\\Nmit, Komma\n",
        ["lrc"] = "[ar:Band]\n[00:01.00]Hallo Welt\n[01:05.25]Zweite Zeile\n[01:07.00]\n",
    };

    public static IEnumerable<object[]> Routes() => Engine.Routes.Select(r => new object[] { r.From, r.To });

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task EveryRouteKeepsTextAndTiming(string from, string to)
    {
        var path = Path.Combine(dir, "movie." + from);
        File.WriteAllText(path, Samples[from]);
        var file = FileClassifier.Classify(path);
        var route = Engine.Routes.Single(r => r.From == from && r.To == to);
        var output = Assert.Single((await Engine.ConvertAsync(file, route, ConversionOptions.Default, null, default)).Files);
        var text = File.ReadAllText(output);
        Assert.Contains("Hallo Welt", text);
        Assert.Contains("Zweite Zeile", text);
        Assert.DoesNotContain("{\\b1}", text);
        Assert.DoesNotContain("<v Anna>", text);
        if (to == "txt") return;
        var cues = SubtitleEngine.Parse(text, to);
        Assert.Equal(2, cues.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), cues[0].Start);
        Assert.Equal(TimeSpan.FromMilliseconds(65_250), cues[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(67), cues[1].End);
    }

    [Fact]
    public void SrtToVttEscapesAndRoundTrips()
    {
        var cues = SubtitleEngine.Parse(Samples["srt"], "srt");
        var vtt = SubtitleEngine.Write(cues, "vtt");
        Assert.StartsWith("WEBVTT", vtt);
        Assert.Contains("&amp; mehr", vtt);
        Assert.Equal(cues, SubtitleEngine.Parse(vtt, "vtt").Select(c => c with { Text = c.Text.Replace("<i>", "").Replace("</i>", "") }).ToList()
                               .Zip(cues).Select(p => p.Second).ToList());
        Assert.Equal("Zweite Zeile\nmit Größe & mehr", SubtitleEngine.Parse(vtt, "vtt")[1].Text);
    }

    [Fact]
    public void ShiftTiming()
    {
        var cues = SubtitleEngine.Parse(Samples["srt"], "srt");
        var later = SubtitleEngine.Shift(cues, TimeSpan.FromMilliseconds(1500));
        Assert.Equal(TimeSpan.FromMilliseconds(2500), later[0].Start);
        var earlier = SubtitleEngine.Shift(cues, TimeSpan.FromSeconds(-2));
        Assert.Equal(TimeSpan.Zero, earlier[0].Start);
        Assert.Equal(TimeSpan.FromMilliseconds(500), earlier[0].End);
        Assert.Single(SubtitleEngine.Shift(cues, TimeSpan.FromSeconds(-66)));
    }

    [Fact]
    public async Task FileWithoutCuesIsRefused()
    {
        var path = Path.Combine(dir, "empty.srt");
        File.WriteAllText(path, "just text\n");
        var route = Engine.Routes.Single(r => r.From == "srt" && r.To == "vtt");
        await Assert.ThrowsAsync<InvalidDataException>(() => Engine.ConvertAsync(FileClassifier.Classify(path), route, ConversionOptions.Default, null, default));
        Assert.Single(Directory.GetFiles(dir));
    }
}
