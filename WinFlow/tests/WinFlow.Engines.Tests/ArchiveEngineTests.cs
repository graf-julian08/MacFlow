using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using WinFlow.Core.Files;
using Xunit;

namespace WinFlow.Engines.Tests;

public class ArchiveEngineTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-arc-").FullName;
    private static readonly ArchiveEngine Engine = new();
    public void Dispose() => Directory.Delete(dir, recursive: true);

    private static string SevenZip => ExternalTool.Find("7za") ?? ExternalTool.Find("7z") ?? throw new InvalidOperationException("7-Zip is needed for the archive tests");

    /// <summary>A folder with nested files, Unicode names, an empty file and binary data.</summary>
    private string MakeFolder()
    {
        var root = Path.Combine(dir, "Folder With Spaces Ü");
        Directory.CreateDirectory(Path.Combine(root, "sub", "deeper"));
        File.WriteAllText(Path.Combine(root, "a.txt"), "hello");
        File.WriteAllText(Path.Combine(root, "Grüße 写真.txt"), "ü");
        File.WriteAllBytes(Path.Combine(root, "empty.dat"), []);
        var random = new byte[200_000];
        new Random(42).NextBytes(random);
        File.WriteAllBytes(Path.Combine(root, "sub", "deeper", "random.bin"), random);
        return root;
    }

    // Names are compared in NFC: macOS stores decomposed names (NFD), archives usually NFC.
    private static Dictionary<string, string> Manifest(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(
            p => Path.GetRelativePath(root, p).Replace('\\', '/').Normalize(System.Text.NormalizationForm.FormC),
            p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));

    private async Task<string> MakeArchive(string format, string folder)
    {
        var path = Path.Combine(dir, "files." + format switch { "tgz" => "tar.gz", "tbz2" => "tar.bz2", "txz" => "tar.xz", _ => format });
        switch (format)
        {
            case "zip": ZipFile.CreateFromDirectory(folder, path); break;
            case "tar": GnuTar(folder, File.Create(path)); break;
            case "tgz":
                await using (var f = File.Create(path))
                await using (var gz = new GZipStream(f, CompressionLevel.Optimal))
                    GnuTar(folder, gz);
                break;
            default:
            {
                // 7z, tar.bz2, tar.xz: made with 7-Zip, independent of WinFlow's writer.
                var tar = Path.Combine(dir, "staging.tar");
                if (format != "7z") GnuTar(folder, File.Create(tar));
                var type = format switch { "7z" => "7z", "tbz2" => "bzip2", _ => "xz" };
                var r = await ExternalTool.RunAsync(SevenZip, ["a", "-t" + type, "-y", "-bd", path, format == "7z" ? "." : tar], default,
                                                    workingDirectory: format == "7z" ? folder : dir);
                Assert.True(r.ExitCode == 0, r.Error + r.Output);
                File.Delete(tar);
                break;
            }
        }
        return path;
    }

    private static void GnuTar(string folder, Stream output)
    {
        using (output)
        using (var writer = new TarWriter(output, TarEntryFormat.Gnu, leaveOpen: true))
            foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                writer.WriteEntry(path, Path.GetRelativePath(folder, path).Replace('\\', '/'));
    }

    /// <summary>Extracts with 7-Zip (not WinFlow) and returns the manifest.</summary>
    private async Task<Dictionary<string, string>> ExtractIndependently(string archive, string format)
    {
        var target = Path.Combine(dir, "check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(target);
        var r = await ExternalTool.RunAsync(SevenZip, ["x", "-y", "-bd", "-o" + target, archive], default);
        Assert.True(r.ExitCode == 0, r.Error + r.Output);
        if (format is "tgz" or "tbz2" or "txz")
        {
            var inner = Directory.GetFiles(target).Single();
            var r2 = await ExternalTool.RunAsync(SevenZip, ["x", "-y", "-bd", "-o" + target, inner], default);
            Assert.True(r2.ExitCode == 0, r2.Error + r2.Output);
            File.Delete(inner);
        }
        return Manifest(target);
    }

    public static IEnumerable<object[]> Routes() => Engine.Routes.Select(r => new object[] { r.From, r.To });

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task EveryRouteKeepsEveryFileByteForByte(string from, string to)
    {
        var folder = MakeFolder();
        var expected = Manifest(folder);
        var source = from == "folder" ? folder : await MakeArchive(from, folder);
        var file = FileClassifier.Classify(source);
        Assert.Equal(from, file.Format!.Id);
        var route = Engine.Routes.Single(r => r.From == from && r.To == to);
        var output = Assert.Single((await Engine.ConvertAsync(file, route, ConversionOptions.Default, null, default)).Files);
        Assert.Equal(to, FileClassifier.Classify(output).Format!.Id);
        var actual = await ExtractIndependently(output, to);
        if (from == "folder")
        {
            // A folder is packed with its own name as the top level.
            actual = actual.ToDictionary(kv => kv.Key.Split('/', 2)[1], kv => kv.Value);
        }
        Assert.Equal(expected.OrderBy(k => k.Key), actual.OrderBy(k => k.Key));
        Assert.Empty(Directory.GetFiles(dir, SafeOutput.TempPrefix + "*"));
    }

    [Fact]
    public async Task ZipSlipIsRejectedAndNothingIsWrittenOutside()
    {
        var evil = Path.Combine(dir, "evil.zip");
        using (var zip = ZipFile.Open(evil, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("ok.txt").Open())) w.Write("ok");
            using (var w = new StreamWriter(zip.CreateEntry("../../escaped.txt").Open())) w.Write("bad");
        }
        var route = Engine.Routes.Single(r => r.From == "zip" && r.To == "tgz");
        await Assert.ThrowsAsync<InvalidDataException>(() => Engine.ConvertAsync(FileClassifier.Classify(evil), route, ConversionOptions.Default, null, default));
        Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "escaped.txt")));
        Assert.Single(Directory.GetFiles(dir));
    }

    [Theory]
    [InlineData("/etc/passwd")] [InlineData("C:\\Windows\\x.dll")] [InlineData("a/../../b")] [InlineData("..\\b")]
    public void UnsafeEntryNames(string key) => Assert.Throws<InvalidDataException>(() => ArchiveEngine.SafeRelativePath(key));

    [Fact]
    public async Task PasswordProtectedArchiveIsRefused()
    {
        var folder = MakeFolder();
        var locked = Path.Combine(dir, "locked.7z");
        var r = await ExternalTool.RunAsync(SevenZip, ["a", "-t7z", "-pSecret1", "-mhe=on", "-y", "-bd", locked, "."], default, workingDirectory: folder);
        Assert.True(r.ExitCode == 0, r.Error + r.Output);
        var route = Engine.Routes.Single(r2 => r2.From == "7z" && r2.To == "zip");
        await Assert.ThrowsAnyAsync<Exception>(() => Engine.ConvertAsync(FileClassifier.Classify(locked), route, ConversionOptions.Default, null, default));
        Assert.False(File.Exists(Path.Combine(dir, "locked.zip")));
    }

    [Fact]
    public async Task CorruptArchiveFailsCleanly()
    {
        var bad = Path.Combine(dir, "broken.zip");
        File.WriteAllBytes(bad, [0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4, 5]);
        var route = Engine.Routes.Single(r => r.From == "zip" && r.To == "tar");
        await Assert.ThrowsAnyAsync<Exception>(() => Engine.ConvertAsync(FileClassifier.Classify(bad), route, ConversionOptions.Default, null, default));
        Assert.Single(Directory.GetFiles(dir));
    }
}
