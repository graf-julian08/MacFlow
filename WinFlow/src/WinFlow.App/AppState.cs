using Microsoft.Win32;
using WinFlow.Core.Settings;

namespace WinFlow.App;

/// <summary>The current settings and how they are applied (autostart, accent, …).</summary>
internal static class AppState
{
    public static WinFlowSettings Settings { get; private set; } = WinFlowSettings.Load();
    public static event Action? Changed;

    public static void Update(WinFlowSettings next)
    {
        next.Save();
        Settings = next;
        Apply();
        Changed?.Invoke();
    }

    public static void Apply()
    {
        UI.Theme.SetAccent(Settings.Accent);
        UI.Theme.Override = Settings.Theme;
        ApplyAutostart(Settings.LaunchAtLogin);
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Per-user autostart entry (no administrator rights).</summary>
    public static void ApplyAutostart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            var exe = Environment.ProcessPath;
            if (enabled && exe is not null) key.SetValue("WinFlow", $"\"{exe}\" --background");
            else if (key.GetValue("WinFlow") is not null) key.DeleteValue("WinFlow");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            System.Diagnostics.Trace.TraceWarning("Autostart could not be changed: " + e.Message);
        }
    }

    public static bool AutostartRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("WinFlow") is string;
    }
}
