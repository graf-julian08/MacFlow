using WinFlow.Core.Files;
using WinFlow.Core.Formats;

namespace WinFlow.App.Menu;

/// <summary>Outcome of one action, shown in the status notice.</summary>
public sealed record ActionResult(bool Success, string Title, string? Detail, IReadOnlyList<string> Outputs)
{
    /// <summary>The user dismissed a dialog: no notice, nothing happened.</summary>
    public bool Cancelled { get; init; }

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
    string? Caption = null,
    string? Note = null)
{
    /// <summary>MORE / BACK segments of a paged menu.</summary>
    public static RadialItem Pager(bool more) => new(more ? "pager.more" : "pager.back", more ? "MORE" : "BACK",
        more ? "\uE712" : "\uE72B", SupportStatus.Verified, (_, _) => Task.FromResult(ActionResult.Fail("", null)),
        Caption: "hold here");

    public bool IsPager => Id.StartsWith("pager.", StringComparison.Ordinal);
}
