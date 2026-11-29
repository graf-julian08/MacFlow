using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinFlow.Core.Settings;

public enum ThemeChoice { System, Light, Dark }
public enum MenuSize { Small, Medium, Large }

/// <summary>
/// All user settings (stored as JSON in %LOCALAPPDATA%\WinFlow\settings.json).
/// Defaults match MacFlow: Shift = Convert, Ctrl = Tools, Alt = Actions.
/// </summary>
public sealed record WinFlowSettings
{
    // General
    public bool LaunchAtLogin { get; init; } = true;
    public bool ShowTrayIcon { get; init; } = true;
    public bool OpenResultInExplorer { get; init; }
    /// <summary>Null = next to the original.</summary>
    public string? OutputFolder { get; init; }
    public bool Paused { get; init; }

    // Shortcuts: which modifier opens which menu ("Shift", "Ctrl", "Alt").
    public string ConvertModifier { get; init; } = "Shift";
    public string ToolsModifier { get; init; } = "Ctrl";
    public string ActionsModifier { get; init; } = "Alt";

    // Appearance
    public ThemeChoice Theme { get; init; } = ThemeChoice.System;
    public bool Animations { get; init; } = true;
    public MenuSize MenuSize { get; init; } = MenuSize.Medium;
    public string Accent { get; init; } = "#FF9500";
    public double AnimationSpeed { get; init; } = 1.0;

    // Conversion
    public int JpegQuality { get; init; } = 90;
    public int WebpQuality { get; init; } = 85;
    public int AvifQuality { get; init; } = 70;
    public bool WarnBeforeLossy { get; init; }

    public static readonly string[] Modifiers = ["Shift", "Ctrl", "Alt"];

    /// <summary>Problems that make the settings unusable (shown in the Settings window).</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        var chosen = new[] { ConvertModifier, ToolsModifier, ActionsModifier };
        if (chosen.Any(m => !Modifiers.Contains(m))) problems.Add("Each menu needs Shift, Ctrl or Alt.");
        if (chosen.Distinct().Count() != chosen.Length) problems.Add("Each menu needs its own modifier key.");
        foreach (var (name, q) in new[] { ("JPEG", JpegQuality), ("WebP", WebpQuality), ("AVIF", AvifQuality) })
            if (q is < 10 or > 100) problems.Add($"{name} quality must be between 10 and 100.");
        if (OutputFolder is { Length: > 0 } folder && !Path.IsPathFullyQualified(folder)) problems.Add("The output folder must be a full path.");
        if (AnimationSpeed is < 0.25 or > 3) problems.Add("Animation speed must be between 0.25× and 3×.");
        return problems;
    }

    /// <summary>The menu a modifier opens, or null.</summary>
    public string? MenuFor(string modifier) =>
        modifier == ConvertModifier ? "Convert" : modifier == ToolsModifier ? "Tools" : modifier == ActionsModifier ? "Actions" : null;

    public double MenuScale => MenuSize switch { MenuSize.Small => 0.85, MenuSize.Large => 1.18, _ => 1.0 };

    // MARK: Storage

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinFlow", "settings.json");

    /// <summary>Loads settings; a missing or damaged file gives the defaults (the damaged file is kept as .bak).</summary>
    public static WinFlowSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return new WinFlowSettings();
            var loaded = JsonSerializer.Deserialize<WinFlowSettings>(File.ReadAllText(path), Json) ?? new WinFlowSettings();
            return loaded.Validate().Count == 0 ? loaded : new WinFlowSettings();
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException)
        {
            try { File.Copy(path, path + ".bak", overwrite: true); } catch (IOException) { }
            return new WinFlowSettings();
        }
    }

    /// <summary>Atomic save (temp file + rename).</summary>
    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        var problems = Validate();
        if (problems.Count > 0) throw new InvalidOperationException(string.Join(" ", problems));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, path, overwrite: true);
    }
}
