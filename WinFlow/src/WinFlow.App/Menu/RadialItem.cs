using WinFlow.Core.Files;
using WinFlow.Core.Formats;

namespace WinFlow.App.Menu;

/// <summary>Outcome of one action, shown in the status notice.</summary>
public sealed record ActionResult(bool Success, string Title, string? Detail, IReadOnlyList<string> Outputs)
{
    public static ActionResult Ok(string title, string? detail, params string[] outputs) => new(true, title, detail, outputs);
    public static ActionResult Fail(string title, string? detail) => new(false, title, detail, []);
}

/// <summary>One segment of the radial menu. Only real, working actions become items.</summary>
public sealed record RadialItem(
    string Id,
    string Label,
    string Glyph,
    SupportStatus Status,
    Func<IReadOnlyList<ClassifiedFile>, CancellationToken, Task<ActionResult>> Run,
    string? Caption = null);
