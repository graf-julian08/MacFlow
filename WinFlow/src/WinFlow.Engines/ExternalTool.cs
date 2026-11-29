using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WinFlow.Engines;

/// <summary>
/// Bundled command-line engines (7-Zip, FFmpeg). WinFlow looks in its own
/// "tools" folder first and only then on PATH. Arguments are passed as a
/// list — never through a shell — so file names cannot inject commands.
/// </summary>
public static class ExternalTool
{
    private static readonly Dictionary<string, string?> Cache = [];

    public static string? Find(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var cached)) return cached;
            var found = Locate(name, Path.Combine(AppContext.BaseDirectory, "tools"), Environment.GetEnvironmentVariable("PATH"));
            Cache[name] = found;
            return found;
        }
    }

    /// <summary>
    /// Bundled tools first: "tools/&lt;name&gt;/", then any "tools/*/" folder
    /// (ffprobe ships inside the ffmpeg folder), then "tools/", then PATH.
    /// </summary>
    internal static string? Locate(string name, string toolsRoot, string? path)
    {
        var exe = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? name + ".exe" : name;
        var bundled = new List<string> { Path.Combine(toolsRoot, name, exe) };
        if (Directory.Exists(toolsRoot))
            bundled.AddRange(Directory.EnumerateDirectories(toolsRoot).Order(StringComparer.OrdinalIgnoreCase).Select(d => Path.Combine(d, exe)));
        bundled.Add(Path.Combine(toolsRoot, exe));
        var onPath = (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Select(dir => Path.Combine(dir, exe));
        return bundled.Concat(onPath).FirstOrDefault(File.Exists);
    }

    public sealed record Result(int ExitCode, string Output, string Error);

    /// <summary>Runs a tool; kills it when cancelled. Output is captured, not shown.</summary>
    public static async Task<Result> RunAsync(string tool, IEnumerable<string> arguments, CancellationToken cancellation,
                                              Action<string>? onErrorLine = null, string? workingDirectory = null)
    {
        var psi = new ProcessStartInfo(tool)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory ?? Path.GetTempPath(),
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var output = new StringBuilder();
        var error = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (error) error.AppendLine(e.Data);
            onErrorLine?.Invoke(e.Data);
        };
        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        process.WaitForExit();   // flush redirected output
        return new Result(process.ExitCode, output.ToString(), error.ToString());
    }

    /// <summary>First line of "tool --version"-style output, for the Engines page.</summary>
    public static string? Version(string name, params string[] arguments)
    {
        var path = Find(name);
        if (path is null) return null;
        try
        {
            var r = RunAsync(path, arguments, CancellationToken.None).GetAwaiter().GetResult();
            var text = (r.Output + r.Error).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return text.FirstOrDefault(l => l.Length > 0);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }
}
