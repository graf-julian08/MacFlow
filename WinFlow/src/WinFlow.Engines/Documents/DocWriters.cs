using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace WinFlow.Engines.Documents;

/// <summary>Writes the document model as TXT, Markdown, HTML, DOCX, ODT, RTF or PDF.</summary>
public static class DocWriters
{
    public static void Write(Doc doc, string format, string path)
    {
        switch (format)
        {
            case "txt": File.WriteAllText(path, Text(doc), new UTF8Encoding(false)); break;
            case "md": File.WriteAllText(path, Markdown(doc), new UTF8Encoding(false)); break;
            case "html": File.WriteAllText(path, Html(doc), new UTF8Encoding(false)); break;
            case "docx": Docx(doc, path); break;
            case "odt": Odt(doc, path); break;
            case "rtf": File.WriteAllText(path, Rtf(doc), Encoding.ASCII); break;
            case "pdf": Pdf(doc, path); break;
            default: throw new NotSupportedException(format);
        }
    }

    // MARK: Text and Markdown

    public static string Text(Doc doc)
    {
        var sb = new StringBuilder();
        var number = new Dictionary<int, int>();
        foreach (var b in doc.Blocks)
        {
            switch (b)
            {
                case Heading h: sb.Append(Doc.Plain(h.Spans)).Append("\n\n"); break;
                case Paragraph p: sb.Append(Doc.Plain(p.Spans)).Append("\n\n"); break;
                case Quote q: sb.Append("  ").Append(Doc.Plain(q.Spans)).Append("\n\n"); break;
                case CodeBlock c: sb.Append(c.Text).Append("\n\n"); break;
                case ListItem l:
                    number[l.Level] = l.Ordered ? number.GetValueOrDefault(l.Level) + 1 : 0;
                    sb.Append(new string(' ', l.Level * 2)).Append(l.Ordered ? $"{number[l.Level]}. " : "• ").Append(Doc.Plain(l.Spans)).Append('\n');
                    break;
                case Table t:
                    foreach (var row in t.Rows) sb.Append(string.Join("\t", row.Select(Doc.Plain))).Append('\n');
                    sb.Append('\n');
                    break;
            }
            if (b is not ListItem) number.Clear();
        }
        return sb.ToString().TrimEnd() + "\n";
    }

    private static string MdInline(IEnumerable<Span> spans) => string.Concat(spans.Select(s =>
    {
        var t = s.Code ? "`" + s.Text + "`" : EscapeMd(s.Text);
        if (s.Bold && s.Italic) t = "***" + t + "***";
        else if (s.Bold) t = "**" + t + "**";
        else if (s.Italic) t = "*" + t + "*";
        return s.Link is null ? t : $"[{t}]({s.Link})";
    }));

    private static string EscapeMd(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text) { if ("\\`*_[]<>|".Contains(c)) sb.Append('\\'); sb.Append(c); }
        return sb.ToString();
    }

    public static string Markdown(Doc doc)
    {
        var sb = new StringBuilder();
        Block? previous = null;
        foreach (var b in doc.Blocks)
        {
            if (previous is ListItem && b is not ListItem) sb.Append('\n');
            switch (b)
            {
                case Heading h: sb.Append(new string('#', h.Level)).Append(' ').Append(MdInline(h.Spans)).Append("\n\n"); break;
                case Paragraph p: sb.Append(MdInline(p.Spans)).Append("\n\n"); break;
                case Quote q: sb.Append("> ").Append(MdInline(q.Spans)).Append("\n\n"); break;
                case CodeBlock c: sb.Append("```\n").Append(c.Text).Append("\n```\n\n"); break;
                case ListItem l: sb.Append(new string(' ', l.Level * 4)).Append(l.Ordered ? "1. " : "- ").Append(MdInline(l.Spans)).Append('\n'); break;
                case Table t when t.Rows.Count > 0:
                    var width = t.Rows.Max(r => r.Count);
                    string Row(IReadOnlyList<IReadOnlyList<Span>> r) => "| " + string.Join(" | ", Enumerable.Range(0, width).Select(i => i < r.Count ? MdInline(r[i]) : "")) + " |\n";
                    sb.Append(Row(t.Rows[0])).Append('|').Append(string.Concat(Enumerable.Repeat(" --- |", width))).Append('\n');
                    foreach (var r in t.Rows.Skip(1)) sb.Append(Row(r));
                    sb.Append('\n');
                    break;
            }
            previous = b;
        }
        return sb.ToString().TrimEnd() + "\n";
    }

    // MARK: HTML

    private static string Enc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string HtmlInline(IEnumerable<Span> spans) => string.Concat(spans.Select(s =>
    {
        var t = Enc(s.Text);
        if (s.Code) t = "<code>" + t + "</code>";
        if (s.Italic) t = "<em>" + t + "</em>";
        if (s.Bold) t = "<strong>" + t + "</strong>";
        return s.Link is null ? t : $"<a href=\"{Enc(s.Link)}\">{t}</a>";
    }));

    public static string Html(Doc doc)
    {
        var sb = new StringBuilder("<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><title>")
            .Append(Enc(doc.Title ?? "Document"))
            .Append("</title>\n<style>body{font-family:'Segoe UI',system-ui,sans-serif;max-width:46em;margin:2em auto;line-height:1.5;padding:0 1em}" +
                    "table{border-collapse:collapse}td,th{border:1px solid #ccc;padding:4px 8px}blockquote{border-left:3px solid #ccc;margin-left:0;padding-left:1em;color:#555}" +
                    "pre{background:#f5f5f5;padding:.8em;overflow:auto}</style></head>\n<body>\n");
        // Open lists, innermost last: (tag, whether its last <li> is still open).
        var open = new List<(string Tag, bool ItemOpen)>();
        void CloseTo(int depth)
        {
            while (open.Count > depth)
            {
                var (tag, itemOpen) = open[^1];
                if (itemOpen) sb.Append("</li>\n");
                sb.Append("</").Append(tag).Append(">\n");
                open.RemoveAt(open.Count - 1);
            }
        }
        foreach (var b in doc.Blocks)
        {
            if (b is ListItem l)
            {
                var tag = l.Ordered ? "ol" : "ul";
                CloseTo(l.Level + 1);
                if (open.Count == l.Level + 1 && open[^1].Tag != tag) CloseTo(l.Level);
                if (open.Count == l.Level + 1 && open[^1].ItemOpen) { sb.Append("</li>\n"); open[^1] = (open[^1].Tag, false); }
                while (open.Count < l.Level + 1)
                {
                    var t = open.Count == l.Level ? tag : "ul";
                    sb.Append('<').Append(t).Append(">\n");
                    open.Add((t, false));
                }
                sb.Append("<li>").Append(HtmlInline(l.Spans));
                open[^1] = (open[^1].Tag, true);
                continue;
            }
            CloseTo(0);
            switch (b)
            {
                case Heading h: sb.Append($"<h{h.Level}>").Append(HtmlInline(h.Spans)).Append($"</h{h.Level}>\n"); break;
                case Paragraph p: sb.Append("<p>").Append(HtmlInline(p.Spans)).Append("</p>\n"); break;
                case Quote q: sb.Append("<blockquote><p>").Append(HtmlInline(q.Spans)).Append("</p></blockquote>\n"); break;
                case CodeBlock c: sb.Append("<pre><code>").Append(Enc(c.Text)).Append("</code></pre>\n"); break;
                case Table t:
                    sb.Append("<table>\n");
                    for (var r = 0; r < t.Rows.Count; r++)
                    {
                        var cell = r == 0 ? "th" : "td";
                        sb.Append("<tr>").Append(string.Concat(t.Rows[r].Select(c => $"<{cell}>{HtmlInline(c)}</{cell}>"))).Append("</tr>\n");
                    }
                    sb.Append("</table>\n");
                    break;
            }
        }
        CloseTo(0);
        return sb.Append("</body></html>\n").ToString();
    }

    // MARK: DOCX (OpenXML)

    public static void Docx(Doc doc, string path)
    {
        using var word = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = word.AddMainDocumentPart();
        main.Document = new W.Document(new W.Body());
        var body = main.Document.Body!;
        AddStyles(main);
        var numbering = AddNumbering(main);
        if (doc.Title is { } title) word.PackageProperties.Title = title;
        W.Run Run(Span s)
        {
            var props = new W.RunProperties();
            if (s.Bold) props.Append(new W.Bold());
            if (s.Italic) props.Append(new W.Italic());
            if (s.Code) props.Append(new W.RunFonts { Ascii = "Consolas", HighAnsi = "Consolas" });
            return new W.Run(props, new W.Text(s.Text) { Space = SpaceProcessingModeValues.Preserve });
        }
        IEnumerable<OpenXmlElement> Runs(IEnumerable<Span> spans)
        {
            foreach (var s in spans)
            {
                if (s.Link is null) { yield return Run(s); continue; }
                var rel = main.AddHyperlinkRelationship(new Uri(s.Link, UriKind.RelativeOrAbsolute), true);
                yield return new W.Hyperlink(Run(s)) { Id = rel.Id };
            }
        }
        W.Paragraph Para(string? style, IEnumerable<Span> spans, W.NumberingProperties? num = null)
        {
            var p = new W.Paragraph();
            var props = new W.ParagraphProperties();
            if (style is not null) props.Append(new W.ParagraphStyleId { Val = style });
            if (num is not null) props.Append(num);
            if (props.HasChildren) p.Append(props);
            foreach (var r in Runs(spans)) p.Append(r);
            return p;
        }
        foreach (var b in doc.Blocks)
        {
            switch (b)
            {
                case Heading h: body.Append(Para("Heading" + h.Level, h.Spans)); break;
                case Paragraph p: body.Append(Para(null, p.Spans)); break;
                case Quote q: body.Append(Para("Quote", q.Spans)); break;
                case CodeBlock c: foreach (var line in c.Text.Split('\n')) body.Append(Para(null, [new Span(line, Code: true)])); break;
                case ListItem l:
                    body.Append(Para("ListParagraph", l.Spans, new W.NumberingProperties(new W.NumberingLevelReference { Val = Math.Min(l.Level, 8) },
                        new W.NumberingId { Val = l.Ordered ? numbering.Ordered : numbering.Bullet })));
                    break;
                case Table t:
                    // Schema order: tblPr, tblGrid, rows; borders top, left, bottom, right, insideH, insideV.
                    var columns = t.Rows.Count == 0 ? 1 : t.Rows.Max(r => r.Count);
                    var table = new W.Table(new W.TableProperties(
                        new W.TableWidth { Type = W.TableWidthUnitValues.Pct, Width = "5000" },
                        new W.TableBorders(
                            new W.TopBorder { Val = W.BorderValues.Single, Size = 4 }, new W.LeftBorder { Val = W.BorderValues.Single, Size = 4 },
                            new W.BottomBorder { Val = W.BorderValues.Single, Size = 4 }, new W.RightBorder { Val = W.BorderValues.Single, Size = 4 },
                            new W.InsideHorizontalBorder { Val = W.BorderValues.Single, Size = 4 }, new W.InsideVerticalBorder { Val = W.BorderValues.Single, Size = 4 })),
                        new W.TableGrid(Enumerable.Range(0, columns).Select(_ => new W.GridColumn { Width = (9638 / columns).ToString() })));
                    foreach (var row in t.Rows)
                        table.Append(new W.TableRow(Enumerable.Range(0, columns).Select(i => new W.TableCell(Para(null, i < row.Count ? row[i] : [])))));
                    body.Append(table);
                    body.Append(new W.Paragraph());
                    break;
            }
        }
        body.Append(new W.SectionProperties(new W.PageSize { Width = 11906, Height = 16838 }, new W.PageMargin { Top = 1134, Bottom = 1134, Left = 1134, Right = 1134 }));
        main.Document.Save();
    }

    private static void AddStyles(MainDocumentPart main)
    {
        var styles = new W.Styles();
        styles.Append(new W.DocDefaults(new W.RunPropertiesDefault(new W.RunPropertiesBaseStyle(
            new W.RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", ComplexScript = "Calibri" }, new W.FontSize { Val = "22" }))));
        styles.Append(new W.Style(new W.StyleName { Val = "Normal" }) { Type = W.StyleValues.Paragraph, StyleId = "Normal", Default = true });
        var sizes = new[] { "40", "32", "28", "26", "24", "22" };
        for (var level = 1; level <= 6; level++)
        {
            styles.Append(new W.Style(
                new W.StyleName { Val = "heading " + level }, new W.BasedOn { Val = "Normal" }, new W.NextParagraphStyle { Val = "Normal" },
                new W.StyleParagraphProperties(new W.KeepNext(), new W.SpacingBetweenLines { Before = "240", After = "120" }, new W.OutlineLevel { Val = level - 1 }),
                new W.StyleRunProperties(new W.Bold(), new W.FontSize { Val = sizes[level - 1] }))
            { Type = W.StyleValues.Paragraph, StyleId = "Heading" + level });
        }
        styles.Append(new W.Style(new W.StyleName { Val = "Quote" }, new W.BasedOn { Val = "Normal" },
            new W.StyleParagraphProperties(new W.Indentation { Left = "720" }), new W.StyleRunProperties(new W.Italic()))
        { Type = W.StyleValues.Paragraph, StyleId = "Quote" });
        styles.Append(new W.Style(new W.StyleName { Val = "List Paragraph" }, new W.BasedOn { Val = "Normal" })
        { Type = W.StyleValues.Paragraph, StyleId = "ListParagraph" });
        main.AddNewPart<StyleDefinitionsPart>().Styles = styles;
    }

    private static (int Bullet, int Ordered) AddNumbering(MainDocumentPart main)
    {
        W.AbstractNum Abstract(int id, bool ordered)
        {
            var a = new W.AbstractNum { AbstractNumberId = id };
            for (var level = 0; level < 9; level++)
            {
                a.Append(new W.Level(
                    new W.StartNumberingValue { Val = 1 },
                    new W.NumberingFormat { Val = ordered ? W.NumberFormatValues.Decimal : W.NumberFormatValues.Bullet },
                    new W.LevelText { Val = ordered ? $"%{level + 1}." : (level % 2 == 0 ? "•" : "◦") },
                    new W.PreviousParagraphProperties(new W.Indentation { Left = (720 + level * 360).ToString(), Hanging = "360" }))
                { LevelIndex = level });
            }
            return a;
        }
        var numbering = new W.Numbering(Abstract(1, false), Abstract(2, true),
            new W.NumberingInstance(new W.AbstractNumId { Val = 1 }) { NumberID = 1 },
            new W.NumberingInstance(new W.AbstractNumId { Val = 2 }) { NumberID = 2 });
        main.AddNewPart<NumberingDefinitionsPart>().Numbering = numbering;
        return (1, 2);
    }

    // MARK: ODT

    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Text_ = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Table_ = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";
    private static readonly XNamespace Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";

    public static void Odt(Doc doc, string path)
    {
        IEnumerable<object> Inline(IEnumerable<Span> spans) => spans.Select(s =>
        {
            object content = s.Text;
            var style = (s.Bold, s.Italic, s.Code) switch { (true, true, _) => "BI", (true, _, _) => "B", (_, true, _) => "I", (_, _, true) => "C", _ => null };
            if (style is not null) content = new XElement(Text_ + "span", new XAttribute(Text_ + "style-name", style), s.Text);
            return s.Link is null ? content : new XElement(Text_ + "a", new XAttribute(Xlink + "type", "simple"), new XAttribute(Xlink + "href", s.Link), content);
        });
        var body = new XElement(Office + "text");
        XElement? list = null;
        var listStack = new Stack<XElement>();
        foreach (var b in doc.Blocks)
        {
            if (b is ListItem l)
            {
                while (listStack.Count > l.Level + 1) listStack.Pop();
                var kind = l.Ordered ? "Numbering" : "Bullets";
                if (listStack.Count == l.Level + 1 && (string?)listStack.Peek().Attribute(Text_ + "style-name") != kind) listStack.Pop();
                while (listStack.Count < l.Level + 1)
                {
                    var newList = new XElement(Text_ + "list", new XAttribute(Text_ + "style-name", l.Ordered ? "Numbering" : "Bullets"));
                    if (listStack.Count == 0) body.Add(newList);
                    else (listStack.Peek().Elements(Text_ + "list-item").LastOrDefault() ?? listStack.Peek()).Add(newList);
                    listStack.Push(newList);
                }
                listStack.Peek().Add(new XElement(Text_ + "list-item", new XElement(Text_ + "p", Inline(l.Spans))));
                continue;
            }
            listStack.Clear();
            list = null;
            switch (b)
            {
                case Heading h: body.Add(new XElement(Text_ + "h", new XAttribute(Text_ + "outline-level", h.Level), Inline(h.Spans))); break;
                case Paragraph p: body.Add(new XElement(Text_ + "p", Inline(p.Spans))); break;
                case Quote q: body.Add(new XElement(Text_ + "p", new XAttribute(Text_ + "style-name", "Quote"), Inline(q.Spans))); break;
                case CodeBlock c: foreach (var line in c.Text.Split('\n')) body.Add(new XElement(Text_ + "p", new XElement(Text_ + "span", new XAttribute(Text_ + "style-name", "C"), line))); break;
                case Table t:
                    var width = t.Rows.Count == 0 ? 0 : t.Rows.Max(r => r.Count);
                    body.Add(new XElement(Table_ + "table",
                        new XElement(Table_ + "table-column", new XAttribute(Table_ + "number-columns-repeated", Math.Max(1, width))),
                        t.Rows.Select(r => new XElement(Table_ + "table-row", Enumerable.Range(0, width).Select(i =>
                            new XElement(Table_ + "table-cell", new XAttribute(Office + "value-type", "string"), new XElement(Text_ + "p", i < r.Count ? Inline(r[i]) : [])))))));
                    break;
            }
        }
        _ = list;
        XElement TextStyle(string name, params XAttribute[] props) => new(Style + "style", new XAttribute(Style + "name", name), new XAttribute(Style + "family", "text"),
            new XElement(Style + "text-properties", props));
        var content = new XDocument(new XElement(Office + "document-content",
            new XAttribute(XNamespace.Xmlns + "office", Office), new XAttribute(XNamespace.Xmlns + "text", Text_), new XAttribute(XNamespace.Xmlns + "table", Table_),
            new XAttribute(XNamespace.Xmlns + "style", Style), new XAttribute(XNamespace.Xmlns + "fo", Fo), new XAttribute(XNamespace.Xmlns + "xlink", Xlink),
            new XAttribute(Office + "version", "1.3"),
            new XElement(Office + "automatic-styles",
                TextStyle("B", new XAttribute(Fo + "font-weight", "bold")),
                TextStyle("I", new XAttribute(Fo + "font-style", "italic")),
                TextStyle("BI", new XAttribute(Fo + "font-weight", "bold"), new XAttribute(Fo + "font-style", "italic")),
                TextStyle("C", new XAttribute(Style + "font-name", "Liberation Mono"))),
            new XElement(Office + "body", body)));
        var manifest = new XDocument(new XElement(Manifest + "manifest", new XAttribute(XNamespace.Xmlns + "manifest", Manifest), new XAttribute(Manifest + "version", "1.3"),
            new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", "/"), new XAttribute(Manifest + "media-type", "application/vnd.oasis.opendocument.text")),
            new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", "content.xml"), new XAttribute(Manifest + "media-type", "text/xml"))));
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        // "mimetype" must come first and be stored uncompressed.
        using (var w = new StreamWriter(zip.CreateEntry("mimetype", CompressionLevel.NoCompression).Open(), new UTF8Encoding(false))) w.Write("application/vnd.oasis.opendocument.text");
        using (var w = zip.CreateEntry("content.xml").Open()) content.Save(w);
        using (var w = zip.CreateEntry("META-INF/manifest.xml").Open()) manifest.Save(w);
    }

    // MARK: RTF

    private static string RtfText(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s)
        {
            if (c is '\\' or '{' or '}') sb.Append('\\').Append(c);
            else if (c == '\t') sb.Append("\\tab ");
            else if (c < 128) sb.Append(c);
            else sb.Append("\\u").Append((short)c).Append('?');
        }
        return sb.ToString();
    }

    private static string RtfInline(IEnumerable<Span> spans) => string.Concat(spans.Select(s =>
    {
        var t = RtfText(s.Text);
        if (s.Code) t = "{\\f1 " + t + "}";
        if (s.Italic) t = "{\\i " + t + "}";
        if (s.Bold) t = "{\\b " + t + "}";
        return s.Link is null ? t : $"{{\\field{{\\*\\fldinst HYPERLINK \"{RtfText(s.Link)}\"}}{{\\fldrslt {{\\ul {t}}}}}}}";
    }));

    public static string Rtf(Doc doc)
    {
        var sb = new StringBuilder("{\\rtf1\\ansi\\ansicpg1252\\deff0{\\fonttbl{\\f0 Calibri;}{\\f1 Consolas;}}\\fs22\n");
        var number = new Dictionary<int, int>();
        foreach (var b in doc.Blocks)
        {
            if (b is not ListItem) number.Clear();
            switch (b)
            {
                case Heading h: sb.Append($"{{\\pard\\sb240\\sa120\\b\\fs{new[] { 40, 32, 28, 26, 24, 22 }[h.Level - 1]} ").Append(RtfInline(h.Spans)).Append("\\par}\n"); break;
                case Paragraph p: sb.Append("{\\pard\\sa120 ").Append(RtfInline(p.Spans)).Append("\\par}\n"); break;
                case Quote q: sb.Append("{\\pard\\li720\\i ").Append(RtfInline(q.Spans)).Append("\\par}\n"); break;
                case CodeBlock c: foreach (var line in c.Text.Split('\n')) sb.Append("{\\pard\\f1 ").Append(RtfText(line)).Append("\\par}\n"); break;
                case ListItem l:
                    number[l.Level] = l.Ordered ? number.GetValueOrDefault(l.Level) + 1 : 0;
                    sb.Append($"{{\\pard\\li{360 + l.Level * 360}\\fi-360 ").Append(l.Ordered ? $"{number[l.Level]}.\\tab " : "\\u8226?\\tab ").Append(RtfInline(l.Spans)).Append("\\par}\n");
                    break;
                case Table t:
                    foreach (var row in t.Rows)
                    {
                        sb.Append("\\trowd");
                        for (var i = 1; i <= row.Count; i++) sb.Append($"\\clbrdrt\\brdrs\\clbrdrb\\brdrs\\clbrdrl\\brdrs\\clbrdrr\\brdrs\\cellx{i * 2400}");
                        foreach (var cell in row) sb.Append("\\pard\\intbl ").Append(RtfInline(cell)).Append("\\cell");
                        sb.Append("\\row\n");
                    }
                    sb.Append("\\pard\\par\n");
                    break;
            }
        }
        return sb.Append('}').ToString();
    }

    // MARK: PDF (simple, text-faithful layout)

    public static string? PdfFontRegular, PdfFontBold;

    private static string FindFont(bool bold) => new[]
    {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), bold ? "segoeuib.ttf" : "segoeui.ttf"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), bold ? "arialbd.ttf" : "arial.ttf"),
        bold ? "/System/Library/Fonts/Supplemental/Arial Bold.ttf" : "/System/Library/Fonts/Supplemental/Arial.ttf",
        bold ? "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf" : "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
    }.FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("No system font for PDF output was found.");

    /// <summary>A4 pages, wrapped text, headings, lists, quotes, code and tables (as rows).</summary>
    public static void Pdf(Doc doc, string path)
    {
        var builder = new PdfDocumentBuilder();
        var regular = builder.AddTrueTypeFont(File.ReadAllBytes(PdfFontRegular ?? FindFont(false)));
        var bold = builder.AddTrueTypeFont(File.ReadAllBytes(PdfFontBold ?? FindFont(true)));
        const double width = 595, height = 842, margin = 64;
        PdfPageBuilder? page = null;
        double y = 0;
        void NewPage() { page = builder.AddPage(width, height); y = height - margin; }
        NewPage();
        double Measure(string text, double size, PdfDocumentBuilder.AddedFont font)
        {
            var letters = page!.MeasureText(text, size, PdfPoint.Origin, font);
            return letters.Count == 0 ? 0 : letters[^1].BoundingBox.Right - letters[0].BoundingBox.Left;
        }
        void Lines(string text, double size, PdfDocumentBuilder.AddedFont font, double indent, string prefix = "")
        {
            var words = text.Replace('\t', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            var line = prefix;
            var available = width - margin * 2 - indent;
            void Emit(string l)
            {
                if (y < margin + size) NewPage();
                y -= size * 1.35;
                page!.AddText(l, size, new PdfPoint(margin + indent, y), font);
            }
            foreach (var word in words)
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Measure(candidate, size, font) > available) { Emit(line); line = new string(' ', prefix.Length) + word; }
                else line = candidate;
            }
            if (line.Trim().Length > 0) Emit(line);
            y -= size * 0.5;
        }
        var number = new Dictionary<int, int>();
        foreach (var b in doc.Blocks)
        {
            if (b is not ListItem) number.Clear();
            switch (b)
            {
                case Heading h: y -= 6; Lines(Doc.Plain(h.Spans), new[] { 20, 16, 14, 13, 12, 11 }[h.Level - 1], bold, 0); break;
                case Paragraph p: Lines(Doc.Plain(p.Spans), 11, p.Spans.All(s => s.Bold) ? bold : regular, 0); break;
                case Quote q: Lines(Doc.Plain(q.Spans), 11, regular, 24); break;
                case CodeBlock c: foreach (var line in c.Text.Split('\n')) Lines(line.Length == 0 ? " " : line, 10, regular, 12); break;
                case ListItem l:
                    number[l.Level] = l.Ordered ? number.GetValueOrDefault(l.Level) + 1 : 0;
                    Lines(Doc.Plain(l.Spans), 11, regular, 14 + l.Level * 18, l.Ordered ? $"{number[l.Level]}. " : "• ");
                    break;
                case Table t: foreach (var row in t.Rows) Lines(string.Join("   |   ", row.Select(Doc.Plain)), 10, regular, 0); break;
            }
        }
        File.WriteAllBytes(path, builder.Build());
    }
}
