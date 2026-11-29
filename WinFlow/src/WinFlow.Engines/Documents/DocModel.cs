namespace WinFlow.Engines.Documents;

/// <summary>Inline text with simple formatting.</summary>
public sealed record Span(string Text, bool Bold = false, bool Italic = false, bool Code = false, string? Link = null);

/// <summary>A block of a document.</summary>
public abstract record Block;
public sealed record Heading(int Level, IReadOnlyList<Span> Spans) : Block;
public sealed record Paragraph(IReadOnlyList<Span> Spans) : Block;
public sealed record ListItem(bool Ordered, int Level, IReadOnlyList<Span> Spans) : Block;
public sealed record Table(IReadOnlyList<IReadOnlyList<IReadOnlyList<Span>>> Rows) : Block;
public sealed record Quote(IReadOnlyList<Span> Spans) : Block;
public sealed record CodeBlock(string Text) : Block;

/// <summary>
/// The common document model all document formats are read into and written
/// from: headings, paragraphs, bold/italic/code/links, nested lists, tables,
/// quotes and code. Fonts, colours, page layout and pictures are not part of
/// it — conversions that lose them are marked LIMITED.
/// </summary>
public sealed record Doc(string? Title, IReadOnlyList<Block> Blocks)
{
    public static string Plain(IEnumerable<Span> spans) => string.Concat(spans.Select(s => s.Text));

    /// <summary>All text in reading order (used for checks and plain text).</summary>
    public string AllText() => string.Join("\n", Blocks.Select(b => b switch
    {
        Heading h => Plain(h.Spans),
        Paragraph p => Plain(p.Spans),
        ListItem l => Plain(l.Spans),
        Quote q => Plain(q.Spans),
        CodeBlock c => c.Text,
        Table t => string.Join("\n", t.Rows.Select(r => string.Join("\t", r.Select(Plain)))),
        _ => "",
    }));

    /// <summary>Joins adjacent spans with equal formatting.</summary>
    public static List<Span> Merge(IEnumerable<Span> spans)
    {
        var list = new List<Span>();
        foreach (var s in spans.Where(s => s.Text.Length > 0))
        {
            if (list.Count > 0 && list[^1] with { Text = "" } == s with { Text = "" }) list[^1] = list[^1] with { Text = list[^1].Text + s.Text };
            else list.Add(s);
        }
        return list;
    }
}
