using System.IO;

namespace WinFlow.App.Diagnostics;

/// <summary>
/// Event log for the end-to-end tests. Writes only when the environment
/// variable WINFLOW_TEST_LOG names a file; normal use writes nothing.
/// </summary>
internal static class TestLog
{
    private static readonly string? Path = Environment.GetEnvironmentVariable("WINFLOW_TEST_LOG");
    private static readonly object Gate = new();

    public static bool Enabled => Path is not null;

    public static void Write(string message)
    {
        if (Path is null) return;
        lock (Gate)
        {
            File.AppendAllText(Path, $"{DateTime.UtcNow:HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
    }
}
