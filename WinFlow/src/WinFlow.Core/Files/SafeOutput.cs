namespace WinFlow.Core.Files;

/// <summary>Raised when a result failed its check; nothing was published.</summary>
public sealed class OutputVerificationException(string message) : IOException(message);

/// <summary>
/// Transactional result files: the content is written to a hidden temporary
/// file next to the destination, checked, and only then renamed to a free
/// name ("Name.ext", "Name (2).ext", …) — an atomic rename on the same
/// volume. A failed or cancelled job never leaves a partial file behind and
/// never overwrites anything.
/// </summary>
public static class SafeOutput
{
    public const string TempPrefix = ".winflow-";

    public static async Task<string> PublishAsync(
        string directory,
        string baseName,
        string extension,
        Func<string, CancellationToken, Task> write,
        Func<string, CancellationToken, Task<string?>> verify,
        CancellationToken cancellation = default)
    {
        Directory.CreateDirectory(directory);
        var ext = extension.TrimStart('.');
        var temp = Path.Combine(directory, $"{TempPrefix}{Guid.NewGuid():N}.{(ext.Length == 0 ? "tmp" : ext)}.tmp");
        try
        {
            await write(temp, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            if (!File.Exists(temp) && !Directory.Exists(temp)) throw new OutputVerificationException("No output was produced.");
            if (File.Exists(temp) && new FileInfo(temp).Length == 0) throw new OutputVerificationException("The output is empty.");
            if (await verify(temp, cancellation).ConfigureAwait(false) is { } problem) throw new OutputVerificationException(problem);
            cancellation.ThrowIfCancellationRequested();
            for (var attempt = 0; ; attempt++)
            {
                var final = OutputPaths.Unique(directory, baseName, ext);
                try
                {
                    if (Directory.Exists(temp)) Directory.Move(temp, final);
                    else File.Move(temp, final, overwrite: false);
                    return final;
                }
                catch (IOException) when (attempt < 20 && (File.Exists(final) || Directory.Exists(final)))
                {
                    // Another process took the name in the meantime: next one.
                }
            }
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>Removes leftovers of a crashed job (only WinFlow's own temp names).</summary>
    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            else if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
