using WinFlow.Core.Files;
using WinFlow.Core.Formats;
using WinFlow.Core.Radial;
using Xunit;

namespace WinFlow.Core.Tests;

public class RadialLayoutTests
{
    [Fact]
    public void SegmentZeroIsAtTheTopAndIndicesGoClockwise()
    {
        var layout = new RadialLayout(4);
        Assert.Equal(0, layout.SegmentAt(0, -90));    // top
        Assert.Equal(1, layout.SegmentAt(90, 0));     // right
        Assert.Equal(2, layout.SegmentAt(0, 90));     // bottom
        Assert.Equal(3, layout.SegmentAt(-90, 0));    // left
    }

    [Fact]
    public void CentreAndFarOutsideAreNotSegments()
    {
        var layout = new RadialLayout(6);
        Assert.Equal(-1, layout.SegmentAt(0, 0));
        Assert.Equal(-1, layout.SegmentAt(30, 30));        // inside the inner radius (57)
        Assert.Equal(-1, layout.SegmentAt(0, -400));       // beyond outer + tolerance
        Assert.Equal(0, layout.SegmentAt(0, -150));        // overshoot within tolerance
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(5)] [InlineData(7)] [InlineData(8)]
    public void LabelCentresHitTheirOwnSegment(int count)
    {
        var layout = new RadialLayout(count);
        for (var i = 0; i < count; i++)
        {
            var (x, y) = layout.LabelCenter(i);
            Assert.Equal(i, layout.SegmentAt(x, y));
        }
    }

    [Fact]
    public void BoundariesBetweenSegments()
    {
        var layout = new RadialLayout(2);              // 0 = top half (-90°..90°), 1 = bottom half
        Assert.Equal(0, layout.SegmentAt(80, -1));
        Assert.Equal(1, layout.SegmentAt(80, 1));
        Assert.Equal(-1, new RadialLayout(0).SegmentAt(0, -90));
    }
}

public class OutputPathsTests
{
    [Fact]
    public void FirstFreeNameFollowsExplorerScheme()
    {
        var taken = new HashSet<string> { Path.Combine("d", "photo.jpg"), Path.Combine("d", "photo (2).jpg") };
        Assert.Equal(Path.Combine("d", "photo (3).jpg"), OutputPaths.Unique("d", "photo", "jpg", taken.Contains));
        Assert.Equal(Path.Combine("d", "photo.png"), OutputPaths.Unique("d", "photo", ".png", taken.Contains));
    }

    [Theory]
    [InlineData("a<b>c:d", "a_b_c_d")]
    [InlineData("name. ", "name")]
    [InlineData("CON", "_CON")]
    [InlineData("com1.backup", "_com1.backup")]
    [InlineData("", "Untitled")]
    [InlineData("Grüße – 写真", "Grüße – 写真")]
    public void SanitizeForWindows(string input, string expected) => Assert.Equal(expected, OutputPaths.Sanitize(input));

    [Theory]
    [InlineData("C:/x/archive.tar.gz", "archive")]
    [InlineData("C:/x/photo.final.jpg", "photo.final")]
    [InlineData("C:/x/README", "README")]
    public void BaseNameHandlesCompoundExtensions(string path, string expected) => Assert.Equal(expected, OutputPaths.BaseName(path));
}

public class ClassifierTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-classify-").FullName;
    public void Dispose() => Directory.Delete(dir, recursive: true);

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Bytes(string ascii, int pad = 32) => [.. System.Text.Encoding.ASCII.GetBytes(ascii), .. new byte[pad]];

    [Fact]
    public void ContentWinsOverAMisleadingExtension()
    {
        var file = FileClassifier.Classify(Write("photo.png", [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[40]]));
        Assert.Equal("jpg", file.Format!.Id);
        Assert.True(file.ExtensionMismatch);
    }

    [Theory]
    [InlineData("a.bin", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "png")]
    [InlineData("a.bin", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }, "pdf")]
    [InlineData("a.bin", new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }, "7z")]
    [InlineData("a.bin", new byte[] { 0x1F, 0x8B, 0x08 }, "gz")]
    [InlineData("a.tar.gz", new byte[] { 0x1F, 0x8B, 0x08 }, "tgz")]
    [InlineData("a.bin", new byte[] { 0x66, 0x4C, 0x61, 0x43 }, "flac")]
    public void SignatureFormats(string name, byte[] head, string expected) =>
        Assert.Equal(expected, FileClassifier.Classify(Write(name, [.. head, .. new byte[40]])).Format!.Id);

    [Fact]
    public void RiffAndIsoMediaBrands()
    {
        Assert.Equal("webp", FileClassifier.Classify(Write("x.dat", Bytes("RIFF\0\0\0\0WEBPVP8 "))).Format!.Id);
        Assert.Equal("wav", FileClassifier.Classify(Write("y.dat", Bytes("RIFF\0\0\0\0WAVEfmt "))).Format!.Id);
        Assert.Equal("heic", FileClassifier.Classify(Write("z.dat", Bytes("\0\0\0\u0018ftypheic"))).Format!.Id);
        Assert.Equal("avif", FileClassifier.Classify(Write("w.dat", Bytes("\0\0\0\u0018ftypavif"))).Format!.Id);
        Assert.Equal("mov", FileClassifier.Classify(Write("v.dat", Bytes("\0\0\0\u0014ftypqt  "))).Format!.Id);
    }

    [Fact]
    public void OfficeContainersKeepTheirIdentity()
    {
        Assert.Equal("docx", FileClassifier.Classify(Write("r.docx", [0x50, 0x4B, 0x03, 0x04, .. new byte[40]])).Format!.Id);
        Assert.Equal("zip", FileClassifier.Classify(Write("r.zip", [0x50, 0x4B, 0x03, 0x04, .. new byte[40]])).Format!.Id);
    }

    [Fact]
    public void TextFormatsByExtensionAndFolders()
    {
        Assert.Equal("csv", FileClassifier.Classify(Write("t.csv", Bytes("a,b\n1,2", 0))).Format!.Id);
        Assert.Equal("srt", FileClassifier.Classify(Write("s.srt", Bytes("1\n00:00:01,000 --> 00:00:02,000\nHi", 0))).Format!.Id);
        Assert.Equal(FileFamily.Folder, FileClassifier.Classify(dir).Family);
        Assert.Null(FileClassifier.Classify(Write("mystery.qqq", Bytes("??", 0))).Format);
    }

    [Fact]
    public void EmptyAndMissingFilesDoNotThrow()
    {
        Assert.Equal("jpg", FileClassifier.Classify(Write("empty.jpg", [])).Format!.Id);   // by extension
        Assert.Null(FileClassifier.Classify(Path.Combine(dir, "missing.qqq")).Format);
    }
}

public class SafeOutputTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-output-").FullName;
    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public async Task PublishesUnderAFreeNameAndNeverOverwrites()
    {
        File.WriteAllText(Path.Combine(dir, "report.txt"), "original");
        var path = await SafeOutput.PublishAsync(dir, "report", "txt",
            (temp, _) => File.WriteAllTextAsync(temp, "new"), (_, _) => Task.FromResult<string?>(null));
        Assert.Equal(Path.Combine(dir, "report (2).txt"), path);
        Assert.Equal("original", File.ReadAllText(Path.Combine(dir, "report.txt")));
        Assert.Equal("new", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(dir, SafeOutput.TempPrefix + "*"));
    }

    [Fact]
    public async Task FailedVerificationLeavesNothing()
    {
        await Assert.ThrowsAsync<OutputVerificationException>(() => SafeOutput.PublishAsync(dir, "bad", "png",
            (temp, _) => File.WriteAllTextAsync(temp, "not a png"), (_, _) => Task.FromResult<string?>("not an image")));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task EmptyOrMissingOutputIsAnError()
    {
        await Assert.ThrowsAsync<OutputVerificationException>(() => SafeOutput.PublishAsync(dir, "empty", "txt",
            (temp, _) => File.WriteAllBytesAsync(temp, []), (_, _) => Task.FromResult<string?>(null)));
        await Assert.ThrowsAsync<OutputVerificationException>(() => SafeOutput.PublishAsync(dir, "none", "txt",
            (_, _) => Task.CompletedTask, (_, _) => Task.FromResult<string?>(null)));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task CancellationLeavesNothing()
    {
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SafeOutput.PublishAsync(dir, "c", "txt",
            async (temp, ct) => { await File.WriteAllTextAsync(temp, "x", ct); cts.Cancel(); }, (_, _) => Task.FromResult<string?>(null), cts.Token));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task UnicodeAndOddNames()
    {
        var path = await SafeOutput.PublishAsync(dir, "Fotos · Grüße 写真 #1", "txt",
            (temp, _) => File.WriteAllTextAsync(temp, "ü"), (_, _) => Task.FromResult<string?>(null));
        Assert.EndsWith("Fotos · Grüße 写真 #1.txt", path);
        Assert.Equal("ü", File.ReadAllText(path));
    }
}

public class RadialPagerTests
{
    private static List<string> Items(int n) => Enumerable.Range(1, n).Select(i => "I" + i).ToList();

    [Fact]
    public void EightOrFewerFitOnOnePage()
    {
        var pager = new RadialPager<string>(Items(8));
        Assert.False(pager.HasPages);
        Assert.Equal(8, pager.Slots.Count);
        Assert.All(pager.Slots, s => Assert.Equal(SlotKind.Item, s.Kind));
    }

    [Fact]
    public void ElevenItemsMakeTwoPages()
    {
        var pager = new RadialPager<string>(Items(11));
        Assert.Equal(2, pager.PageCount);
        Assert.Equal(["I1", "I2", "I3", "I4", "I5", "I6", "I7"], pager.Slots.Take(7).Select(s => s.Item));
        Assert.Equal(SlotKind.More, pager.Slots[7].Kind);
        Assert.True(pager.Hover(7));
        pager.Activate(7);
        Assert.Equal(1, pager.Page);
        Assert.Equal(["I8", "I9", "I10", "I11"], pager.Slots.Take(4).Select(s => s.Item));
        Assert.Equal(SlotKind.Back, pager.Slots[^1].Kind);
    }

    [Fact]
    public void LockedUntilThePointerLeavesThePager()
    {
        var pager = new RadialPager<string>(Items(20));
        pager.Activate(7);                       // MORE → page 2, locked
        Assert.True(pager.Locked);
        Assert.False(pager.Hover(pager.Slots.Count - 1));   // still on MORE/BACK: no flip back
        Assert.False(pager.Hover(-1));           // centre re-arms
        Assert.False(pager.Locked);
        Assert.True(pager.Hover(pager.Slots.Count - 1));
    }

    [Fact]
    public void ThreePagesAndBack()
    {
        var pager = new RadialPager<string>(Items(20));    // 7 + 7 + 6
        Assert.Equal(3, pager.PageCount);
        pager.Activate(7);
        pager.Hover(0);
        pager.Activate(7);
        Assert.Equal(2, pager.Page);
        Assert.Equal(SlotKind.Back, pager.Slots[^1].Kind);
        Assert.Equal(["I15", "I16", "I17", "I18", "I19", "I20"], pager.Slots.Where(s => s.Kind == SlotKind.Item).Select(s => s.Item));
        pager.Hover(0);
        pager.Activate(pager.Slots.Count - 1);
        Assert.Equal(0, pager.Page);
    }
}

public class FileTransferTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("wf-transfer-").FullName;
    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Make(string relative, string content = "x")
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public async Task CopyKeepsOriginalAndNeverOverwrites()
    {
        var source = Make("src/Bericht Ü.txt", "neu");
        Make("dst/Bericht Ü.txt", "alt");
        var result = await FileTransfer.TransferAsync([source], Path.Combine(root, "dst"), move: false);
        Assert.Equal(Path.Combine(root, "dst", "Bericht Ü (2).txt"), result[0].Destination);
        Assert.Equal("neu", File.ReadAllText(result[0].Destination));
        Assert.Equal("alt", File.ReadAllText(Path.Combine(root, "dst", "Bericht Ü.txt")));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task MoveFilesAndFolders()
    {
        var file = Make("src/a.tar.gz", "gz");
        Make("src/folder/inner/b.txt", "b");
        Directory.CreateDirectory(Path.Combine(root, "dst"));
        var result = await FileTransfer.TransferAsync([file, Path.Combine(root, "src", "folder")], Path.Combine(root, "dst"), move: true);
        Assert.False(File.Exists(file));
        Assert.False(Directory.Exists(Path.Combine(root, "src", "folder")));
        Assert.Equal("gz", File.ReadAllText(Path.Combine(root, "dst", "a.tar.gz")));
        Assert.Equal("b", File.ReadAllText(Path.Combine(root, "dst", "folder", "inner", "b.txt")));
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task FolderCopyIsComplete()
    {
        Make("src/f/1.txt", "1");
        Make("src/f/sub/2.txt", "2");
        Directory.CreateDirectory(Path.Combine(root, "src", "f", "empty"));
        Directory.CreateDirectory(Path.Combine(root, "dst"));
        var result = await FileTransfer.TransferAsync([Path.Combine(root, "src", "f")], Path.Combine(root, "dst"), move: false);
        Assert.True(FileTransfer.SameContent(Path.Combine(root, "src", "f"), result[0].Destination));
        Assert.True(Directory.Exists(Path.Combine(root, "dst", "f", "empty")));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(root, "dst"), SafeOutput.TempPrefix + "*"));
    }

    [Fact]
    public async Task FolderCannotGoIntoItself()
    {
        Make("f/sub/x.txt");
        await Assert.ThrowsAsync<IOException>(() => FileTransfer.TransferAsync([Path.Combine(root, "f")], Path.Combine(root, "f", "sub"), move: true));
        Assert.True(File.Exists(Path.Combine(root, "f", "sub", "x.txt")));
    }

    [Fact]
    public async Task MissingSourceOrTargetFailsBeforeAnything()
    {
        var a = Make("a.txt");
        await Assert.ThrowsAsync<FileNotFoundException>(() => FileTransfer.TransferAsync([a, Path.Combine(root, "gone.txt")], root, move: true));
        Assert.True(File.Exists(a));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => FileTransfer.TransferAsync([a], Path.Combine(root, "nope"), move: false));
    }
}

public class SettingsTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-settings-").FullName;
    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public void DefaultsMatchMacFlow()
    {
        var s = new WinFlow.Core.Settings.WinFlowSettings();
        Assert.Equal("Convert", s.MenuFor("Shift"));
        Assert.Equal("Tools", s.MenuFor("Ctrl"));
        Assert.Equal("Actions", s.MenuFor("Alt"));
        Assert.Empty(s.Validate());
        Assert.Equal("#FF9500", s.Accent);
    }

    [Fact]
    public void SaveAndLoadRoundTrip()
    {
        var path = Path.Combine(dir, "settings.json");
        var s = new WinFlow.Core.Settings.WinFlowSettings { ConvertModifier = "Alt", ActionsModifier = "Shift", JpegQuality = 80, Theme = WinFlow.Core.Settings.ThemeChoice.Dark, OutputFolder = dir };
        s.Save(path);
        Assert.Equal(s, WinFlow.Core.Settings.WinFlowSettings.Load(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void ConflictsAreRejected()
    {
        var s = new WinFlow.Core.Settings.WinFlowSettings { ToolsModifier = "Shift" };
        Assert.Contains("own modifier", string.Join(" ", s.Validate()));
        Assert.Throws<InvalidOperationException>(() => s.Save(Path.Combine(dir, "x.json")));
        Assert.NotEmpty(new WinFlow.Core.Settings.WinFlowSettings { JpegQuality = 5 }.Validate());
        Assert.NotEmpty(new WinFlow.Core.Settings.WinFlowSettings { OutputFolder = "relative\\path" }.Validate());
    }

    [Fact]
    public void DamagedFileFallsBackToDefaultsAndIsKept()
    {
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{ not json");
        Assert.Equal(new WinFlow.Core.Settings.WinFlowSettings(), WinFlow.Core.Settings.WinFlowSettings.Load(path));
        Assert.True(File.Exists(path + ".bak"));
        Assert.Equal(new WinFlow.Core.Settings.WinFlowSettings(), WinFlow.Core.Settings.WinFlowSettings.Load(Path.Combine(dir, "missing.json")));
    }
}
