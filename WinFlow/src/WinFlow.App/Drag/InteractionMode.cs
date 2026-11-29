namespace WinFlow.App.Drag;

/// <summary>The three radial menus (MacFlow: ⇧ Convert, ⌘ Tools, ⌃ Actions).</summary>
public enum InteractionMode { Convert, Tools, Actions }

/// <summary>Modifier keys that can open a mode (configurable in Settings).</summary>
public enum ModifierKey { Shift, Ctrl, Alt }

public static class InteractionModeText
{
    public static string Title(this InteractionMode mode) => mode switch
    {
        InteractionMode.Convert => "Convert",
        InteractionMode.Tools => "Tools",
        _ => "Actions",
    };
}
