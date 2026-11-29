namespace WinFlow.Core.Files;

/// <summary>
/// Result file names: never overwrite. "Name.ext", then "Name (2).ext",
/// "Name (3).ext", … — the same scheme as MacFlow and Windows Explorer.
/// </summary>
public static class OutputPaths
{
    /// <summary>Characters Windows does not allow in file names.</summary>
    private static readonly char[] Invalid = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// A path in <paramref name="directory"/> for <paramref name="baseName"/>
    /// with <paramref name="extension"/> (without dot) that does not exist yet.
    /// </summary>
    public static string Unique(string directory, string baseName, string extension, Func<string, bool>? exists = null)
    {
        exists ??= p => File.Exists(p) || Directory.Exists(p);
        var name = Sanitize(baseName);
        var ext = string.IsNullOrEmpty(extension) ? "" : "." + extension.TrimStart('.');
        var candidate = Path.Combine(directory, name + ext);
        for (var n = 2; exists(candidate); n++)
        {
            if (n > 100_000) throw new IOException("No free file name found.");
            candidate = Path.Combine(directory, $"{name} ({n}){ext}");
        }
        return candidate;
    }

    /// <summary>
    /// Base name without extension. "archive.tar.gz" keeps "archive" for
    /// compound extensions.
    /// </summary>
    public static string BaseName(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        foreach (var compound in new[] { ".tar.gz", ".tar.bz2", ".tar.xz", ".tar.zst" })
        {
            if (name.EndsWith(compound, StringComparison.OrdinalIgnoreCase)) return name[..^compound.Length];
        }
        return Directory.Exists(path) ? name : Path.GetFileNameWithoutExtension(name);
    }

    /// <summary>Makes a name safe for Windows (invalid characters, reserved names, trailing dots/spaces).</summary>
    public static string Sanitize(string name)
    {
        var chars = name.Select(c => Invalid.Contains(c) || c < 32 ? '_' : c).ToArray();
        var cleaned = new string(chars).TrimEnd(' ', '.');
        if (cleaned.Length == 0) cleaned = "Untitled";
        if (ReservedNames.Contains(cleaned.Split('.')[0])) cleaned = "_" + cleaned;
        return cleaned;
    }
}
