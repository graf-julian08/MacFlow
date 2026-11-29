using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;
using SharpCompress.Writers;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;

namespace WinFlow.Engines;

/// <summary>
/// Archives: ZIP, 7Z, RAR (read), TAR, TAR.GZ, TAR.BZ2, TAR.XZ, and folders.
/// Conversion = safe extraction to a private temp folder, then packing into
/// the target. The new archive is read back and compared file by file
/// (paths, sizes, SHA-256) with the source before it is published.
/// </summary>
public sealed class ArchiveEngine : IConverter
{
    public string Name => "Archives (SharpCompress" + (SevenZip is null ? "" : ", 7-Zip") + ")";

    /// <summary>Extraction limits against archive bombs.</summary>
    public const long MaxExtractedBytes = 64L * 1024 * 1024 * 1024;
    public const int MaxEntries = 200_000;

    private static string? SevenZip => ExternalTool.Find("7za") ?? ExternalTool.Find("7z");

    // RAR can be read by SharpCompress but is not offered until a real RAR test file covers it.
    private static readonly string[] Sources = ["zip", "7z", "tar", "tgz", "tbz2", "txz", "folder"];

    public IReadOnlyList<ConversionRoute> Routes { get; }

    public ArchiveEngine()
    {
        var targets = new List<string> { "zip", "tgz", "tbz2", "tar" };
        if (SevenZip is not null) targets.AddRange(["7z", "txz"]);
        Routes = Sources.SelectMany(from => targets.Where(to => to != from)
            .Select(to => new ConversionRoute(from, to, SupportStatus.Verified, Name,
                from == "folder" ? null : "File contents are repacked unchanged; archive comments and permissions may not carry over."))).ToList();
    }

    public async Task<ConversionOutput> ConvertAsync(ClassifiedFile file, ConversionRoute route, ConversionOptions options,
                                                     IProgress<double>? progress, CancellationToken cancellation)
    {
        var work = Directory.CreateTempSubdirectory("winflow-archive-");
        try
        {
            string content;
            if (route.From == "folder")
            {
                content = Path.GetFullPath(file.Path);
            }
            else
            {
                content = Path.Combine(work.FullName, "content");
                Directory.CreateDirectory(content);
                await Task.Run(() => Extract(file.Path, route.From, content, cancellation), cancellation);
            }
            progress?.Report(0.5);
            var manifest = Manifest(content);
            if (manifest.Count == 0 && route.From != "folder") throw new InvalidDataException("The archive is empty.");
            var name = route.From == "folder" ? Path.GetFileName(content.TrimEnd(Path.DirectorySeparatorChar)) : OutputPaths.BaseName(file.Path);
            var path = await SafeOutput.PublishAsync(ConversionCatalog.OutputDirectory(file, options), name, FormatRegistry.Require(route.To).PrimaryExtension,
                (temp, ct) => Pack(content, temp, route.To, route.From == "folder" ? name : null, work.FullName, ct),
                (temp, ct) => Task.Run(() => VerifyArchive(temp, route.To, manifest, route.From == "folder" ? name : null, work.FullName, ct), ct),
                cancellation);
            progress?.Report(1);
            return new ConversionOutput([path], route.Note);
        }
        finally
        {
            try { work.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // MARK: Extraction (safe)

    /// <summary>
    /// Extracts every file entry into <paramref name="destination"/>. Entries
    /// with absolute paths or ".." are rejected (zip slip); size and count
    /// are limited (archive bombs).
    /// </summary>
    public static void Extract(string archive, string format, string destination, CancellationToken cancellation)
    {
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        long total = 0;
        var count = 0;
        void WriteEntry(string? key, bool isDirectory, long size, Action<Stream> copy)
        {
            cancellation.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(key)) return;
            var relative = SafeRelativePath(key);
            var target = Path.GetFullPath(Path.Combine(root, relative));
            if (!target.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException($"Unsafe path in archive: {key}");
            if (isDirectory)
            {
                Directory.CreateDirectory(target);
                return;
            }
            if (++count > MaxEntries) throw new InvalidDataException("The archive contains too many files.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
            using var limited = new LimitStream(output, MaxExtractedBytes - total);
            copy(limited);
            total += output.Length;
        }

        if (format is "zip" or "7z" or "rar")
        {
            using var opened = ArchiveFactory.OpenArchive(archive);
            foreach (var entry in opened.Entries)
            {
                if (entry.IsEncrypted) throw new InvalidDataException("The archive is password-protected.");
                WriteEntry(entry.Key, entry.IsDirectory, entry.Size, s => { using var e = entry.OpenEntryStream(); e.CopyTo(s); });
            }
        }
        else
        {
            using var stream = File.OpenRead(archive);
            using var reader = ReaderFactory.OpenReader(stream);
            while (reader.MoveToNextEntry())
            {
                var entry = reader.Entry;
                if (entry.IsEncrypted) throw new InvalidDataException("The archive is password-protected.");
                WriteEntry(entry.Key, entry.IsDirectory, entry.Size, s => reader.WriteEntryTo(s));
            }
        }
    }

    internal static string SafeRelativePath(string key)
    {
        var parts = key.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (key.StartsWith('/') || key.StartsWith('\\') || (key.Length > 1 && key[1] == ':') || parts.Any(p => p is ".." or "."))
            throw new InvalidDataException($"Unsafe path in archive: {key}");
        return Path.Combine(parts.Select(OutputPaths.Sanitize).ToArray());
    }

    // MARK: Packing

    private static async Task Pack(string content, string temp, string to, string? folderName, string work, CancellationToken ct)
    {
        switch (to)
        {
            case "zip":
                await Task.Run(() => ZipFile.CreateFromDirectory(content, temp, CompressionLevel.Optimal, includeBaseDirectory: folderName is not null, System.Text.Encoding.UTF8), ct);
                break;
            case "tar":
            case "tgz":
            {
                await using var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
                await using Stream target = to == "tgz" ? new GZipStream(file, CompressionLevel.Optimal) : file;
                await WriteTar(content, target, folderName, ct);
                break;
            }
            case "tbz2":
                await Task.Run(() =>
                {
                    using var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
                    using var writer = WriterFactory.OpenWriter(file, ArchiveType.Tar, new WriterOptions(CompressionType.BZip2));
                    foreach (var path in Directory.EnumerateFiles(content, "*", SearchOption.AllDirectories))
                    {
                        ct.ThrowIfCancellationRequested();
                        writer.Write(EntryName(content, path, folderName), path);
                    }
                }, ct);
                break;
            case "7z":
                await SevenZipPack(["a", "-t7z", "-mx=7", "-y", "-bd", temp], content, folderName, ct, "7z");
                break;
            case "txz":
            {
                var tar = Path.Combine(work, "pack.tar");
                await using (var file = new FileStream(tar, FileMode.Create, FileAccess.Write)) await WriteTar(content, file, folderName, ct);
                var tool = SevenZip ?? throw new InvalidOperationException("7-Zip is not available.");
                var r = await ExternalTool.RunAsync(tool, ["a", "-txz", "-mx=7", "-y", "-bd", temp, tar], ct);
                if (r.ExitCode != 0) throw new IOException("7-Zip failed: " + r.Error.Trim());
                break;
            }
            default:
                throw new NotSupportedException(to);
        }
    }

    /// <summary>7-Zip appends ".7z" when the name lacks it, so pack under a temp name and move.</summary>
    private static async Task SevenZipPack(string[] args, string content, string? folderName, CancellationToken ct, string ext)
    {
        var tool = SevenZip ?? throw new InvalidOperationException("7-Zip is not available.");
        var destination = args[^1];
        var staging = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetFileName(destination) + "." + ext);
        var list = args[..^1].Append(staging).ToList();
        // Pack the folder itself (named) or its contents.
        var workdir = folderName is null ? content : Path.GetDirectoryName(content)!;
        list.Add(folderName is null ? "." : Path.GetFileName(content));
        try
        {
            var r = await ExternalTool.RunAsync(tool, list, ct, workingDirectory: workdir);
            if (r.ExitCode != 0) throw new IOException("7-Zip failed: " + r.Error.Trim());
            File.Move(staging, destination);
        }
        finally
        {
            SafeOutput.TryDelete(staging);
        }
    }

    private static async Task WriteTar(string content, Stream target, string? folderName, CancellationToken ct)
    {
        // GNU format: Unicode and long names, readable by old 7-Zip, GNU tar, bsdtar and Windows tar.exe.
        await using var writer = new TarWriter(target, TarEntryFormat.Gnu, leaveOpen: true);
        foreach (var path in Directory.EnumerateFiles(content, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            await writer.WriteEntryAsync(path, EntryName(content, path, folderName), ct);
        }
    }

    private static string EntryName(string root, string path, string? folderName)
    {
        var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
        return folderName is null ? relative : folderName + "/" + relative;
    }

    // MARK: Verification

    private static Dictionary<string, (long Size, string Hash)> Manifest(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(
            p => Path.GetRelativePath(root, p).Replace('\\', '/'),
            p => (new FileInfo(p).Length, Hash(p)));

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Extracts the new archive and compares every file with the source.</summary>
    private static string? VerifyArchive(string temp, string format, Dictionary<string, (long Size, string Hash)> expected, string? folderName, string work, CancellationToken ct)
    {
        var check = Path.Combine(work, "verify-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(check);
        try
        {
            // 7-Zip and SharpCompress identify the format from the content, not from ".tmp".
            Extract(temp, format, check, ct);
            var root = folderName is null ? check : Path.Combine(check, folderName);
            if (!Directory.Exists(root)) return "The folder is missing in the new archive.";
            var actual = Manifest(root);
            if (actual.Count != expected.Count) return $"The new archive has {actual.Count} files instead of {expected.Count}.";
            foreach (var (name, value) in expected)
            {
                if (!actual.TryGetValue(name, out var got)) return $"\"{name}\" is missing in the new archive.";
                if (got != value) return $"\"{name}\" differs in the new archive.";
            }
            return null;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or InvalidOperationException or ArchiveException)
        {
            return "The new archive could not be read back: " + e.Message;
        }
        finally
        {
            try { Directory.Delete(check, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>Stops writing past a byte budget (archive bomb protection).</summary>
    private sealed class LimitStream(Stream inner, long budget) : Stream
    {
        private long written;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => written;
        public override long Position { get => written; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count)
        {
            written += count;
            if (written > budget) throw new InvalidDataException("The archive expands to more than 64 GB.");
            inner.Write(buffer, offset, count);
        }
    }
}
