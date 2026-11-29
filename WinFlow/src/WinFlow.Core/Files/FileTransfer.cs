using System.Security.Cryptography;

namespace WinFlow.Core.Files;

/// <summary>
/// Copy and move for the "Copy to…" / "Move to…" actions. Never overwrites
/// (free names "Name (2).ext"); a move on the same volume is an atomic
/// rename; across volumes the copy is verified (size and SHA-256) before the
/// original is removed. A folder can never be moved or copied into itself.
/// </summary>
public static class FileTransfer
{
    public sealed record Item(string Source, string Destination);

    public static async Task<IReadOnlyList<Item>> TransferAsync(IReadOnlyList<string> sources, string destinationFolder, bool move,
                                                                IProgress<double>? progress = null, CancellationToken cancellation = default)
    {
        var target = Path.GetFullPath(destinationFolder);
        if (!Directory.Exists(target)) throw new DirectoryNotFoundException($"The folder \"{target}\" does not exist.");
        foreach (var source in sources)
        {
            var full = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar);
            if (Directory.Exists(full) && (target + Path.DirectorySeparatorChar).StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"\"{Path.GetFileName(full)}\" cannot be placed inside itself.");
            if (!File.Exists(full) && !Directory.Exists(full)) throw new FileNotFoundException($"\"{full}\" no longer exists.");
        }
        var done = new List<Item>();
        for (var i = 0; i < sources.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var source = Path.GetFullPath(sources[i]).TrimEnd(Path.DirectorySeparatorChar);
            var isFolder = Directory.Exists(source);
            var name = Path.GetFileName(source);
            var stem = isFolder ? name : OutputPaths.BaseName(source);
            var ext = isFolder ? "" : name[stem.Length..].TrimStart('.');
            var destination = OutputPaths.Unique(target, stem, ext);
            if (move && SameVolume(source, target))
            {
                if (isFolder) Directory.Move(source, destination);
                else File.Move(source, destination, overwrite: false);
            }
            else
            {
                if (isFolder) await CopyFolderAsync(source, destination, cancellation);
                else await CopyFileAsync(source, destination, cancellation);
                if (move)
                {
                    // Only after the copy is proven identical.
                    if (!SameContent(source, destination)) throw new IOException($"The copy of \"{name}\" differs; the original was kept.");
                    if (isFolder) Directory.Delete(source, recursive: true);
                    else File.Delete(source);
                }
            }
            done.Add(new Item(source, destination));
            progress?.Report((i + 1) / (double)sources.Count);
        }
        return done;
    }

    private static bool SameVolume(string a, string b) =>
        string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase);

    private static async Task CopyFileAsync(string source, string destination, CancellationToken ct)
    {
        var temp = Path.Combine(Path.GetDirectoryName(destination)!, SafeOutput.TempPrefix + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20, useAsync: true))
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
                await input.CopyToAsync(output, ct);
            File.SetLastWriteTimeUtc(temp, File.GetLastWriteTimeUtc(source));
            File.Move(temp, destination, overwrite: false);
        }
        finally
        {
            SafeOutput.TryDelete(temp);
        }
    }

    private static async Task CopyFolderAsync(string source, string destination, CancellationToken ct)
    {
        var temp = Path.Combine(Path.GetDirectoryName(destination)!, SafeOutput.TempPrefix + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(temp, Path.GetRelativePath(source, dir)));
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                var to = Path.Combine(temp, Path.GetRelativePath(source, file));
                await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20, useAsync: true);
                await using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
                await input.CopyToAsync(output, ct);
            }
            Directory.Move(temp, destination);
        }
        finally
        {
            SafeOutput.TryDelete(temp);
        }
    }

    /// <summary>Same files with the same bytes (folders: every file).</summary>
    public static bool SameContent(string a, string b)
    {
        if (File.Exists(a)) return File.Exists(b) && new FileInfo(a).Length == new FileInfo(b).Length && Hash(a) == Hash(b);
        var left = Directory.EnumerateFiles(a, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(a, p)).Order().ToList();
        var right = Directory.EnumerateFiles(b, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(b, p)).Order().ToList();
        return left.SequenceEqual(right) && left.All(r => SameContent(Path.Combine(a, r), Path.Combine(b, r)));
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
