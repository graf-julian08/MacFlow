namespace WinFlow.Engines.Tests;

internal static class TestDirectory
{
    /// <summary>Deletes a test folder, retrying while a virus scanner still looks at new files.</summary>
    public static void Delete(string dir)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 20) { Thread.Sleep(250); }
            catch (UnauthorizedAccessException) when (attempt < 20) { Thread.Sleep(250); }
        }
    }
}
