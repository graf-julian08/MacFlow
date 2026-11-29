using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using HtmlAgilityPack;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace WinFlow.Engines.Documents;

/// <summary>Reads TXT, Markdown, HTML, DOCX, ODT and RTF into the document model.</summary>
public static class DocReaders
{
    public static Doc Read(string path, string format) => format switch
    {
        "txt" => Text(DataEngine.ReadText(path)),
        "md" => Markdown(DataEngine.ReadText(path)),
        "html" => Html(DataEngine.ReadText(path)),
        "docx" => Docx(path),
        "odt" => Odt(path),
        "rtf" => Rtf(File.ReadAllText(path, Encoding.Latin1)),
        _ => throw new NotSupportedException(format),
    };

    // MARK: Plain text

    public static Doc Text(string text)
    {
        var blocks = text.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim('\n')).Where(p => p.Trim().Length > 0)
            .Select(p => (Block)new Paragraph([new Span(p)])).ToList();
        return new Doc(null, blocks);
    }

    // MARK: Markdown (Markdig)

    public static Doc Markdown(string text)
    {
        var pipeline = new MarkdownPipelineBuilder().UsePipeTables().UseEmphasisExtras().Build();
        var document = Markdig.Markdown.Parse(text, pipeline);
        var blocks = new List<Block>();
        void Walk(ContainerBlock container, int listLevel)
        {
            foreach (var block in container)
            {
                switch (block)
                {
                    case HeadingBlock h: blocks.Add(new Heading(h.Level, Inlines(h.Inline))); break;
                    case ParagraphBlock p: blocks.Add(new Paragraph(Inlines(p.Inline))); break;
                    case QuoteBlock q:
                        foreach (var inner in q.OfType<ParagraphBlock>()) blocks.Add(new Quote(Inlines(inner.Inline)));
                        break;
                    case Markdig.Syntax.CodeBlock code:
                        blocks.Add(new CodeBlock(string.Join("\n", code.Lines.Lines.Take(code.Lines.Count).Select(l => l.ToString()))));
                        break;
                    case ListBlock list:
                        WalkList(list, listLevel);
                        break;
                    case Markdig.Extensions.Tables.Table table:
                        blocks.Add(new Table(table.OfType<Markdig.Extensions.Tables.TableRow>()
                            .Select(r => (IReadOnlyList<IReadOnlyList<Span>>)r.OfType<Markdig.Extensions.Tables.TableCell>()
                                .Select(c => (IReadOnlyList<Span>)c.OfType<ParagraphBlock>().SelectMany(p => Inlines(p.Inline)).ToList()).ToList()).ToList()));
                        break;
                    case ContainerBlock other: Walk(other, listLevel); break;
                }
            }
        }
        void WalkList(ListBlock list, int level)
        {
            foreach (var item in list.OfType<ListItemBlock>())
            {
                var first = item.OfType<ParagraphBlock>().FirstOrDefault();
                blocks.Add(new ListItem(list.IsOrdered, level, first is null ? [] : Inlines(first.Inline)));
                foreach (var nested in item.OfType<ListBlock>()) WalkList(nested, level + 1);
            }
        }
        Walk(document, 0);
        var title = blocks.OfType<Heading>().FirstOrDefault(h => h.Level == 1) is { } t ? Doc.Plain(t.Spans) : null;
        return new Doc(title, blocks);
    }

    private static List<Span> Inlines(ContainerInline? container)
    {
        var spans = new List<Span>();
        void Walk(Inline? inline, bool bold, bool italic, string? link)
        {
            for (var node = inline; node is not null; node = node.NextSibling)
            {
                switch (node)
                {
                    case LiteralInline l: spans.Add(new Span(l.Content.ToString(), bold, italic, false, link)); break;
                    case CodeInline c: spans.Add(new Span(c.Content, bold, italic, true, link)); break;
                    case LineBreakInline: spans.Add(new Span(" ", bold, italic, false, link)); break;
                    case EmphasisInline e: Walk(e.FirstChild, bold || e.DelimiterCount >= 2, italic || e.DelimiterCount % 2 == 1, link); break;
                    case LinkInline a when !a.IsImage: Walk(a.FirstChild, bold, italic, a.Url); break;
                    case HtmlEntityInline h: spans.Add(new Span(h.Transcoded.ToString(), bold, italic, false, link)); break;
                    case ContainerInline other: Walk(other.FirstChild, bold, italic, link); break;
                }
            }
        }
        Walk(container?.FirstChild, false, false, null);
        return Doc.Merge(spans);
    }

    // MARK: HTML (HtmlAgilityPack)

    public static Doc Html(string html)
    {
        var page = new HtmlDocument();
        page.LoadHtml(html);
        var body = page.DocumentNode.SelectSingleNode("//body") ?? page.DocumentNode;
        var blocks = new List<Block>();
        void Walk(HtmlNode node, int listLevel, bool? ordered)
        {
            foreach (var child in node.ChildNodes)
            {
                switch (child.Name)
                {
                    case "h1" or "h2" or "h3" or "h4" or "h5" or "h6": blocks.Add(new Heading(child.Name[1] - '0', HtmlInlines(child))); break;
                    case "p": blocks.Add(new Paragraph(HtmlInlines(child))); break;
                    case "blockquote": blocks.Add(new Quote(HtmlInlines(child))); break;
                    case "pre": blocks.Add(new CodeBlock(HtmlEntity.DeEntitize(child.InnerText).TrimEnd())); break;
                    case "ul" or "ol": WalkList(child, listLevel); break;
                    case "table":
                        blocks.Add(new Table(child.SelectNodes(".//tr")?.Select(tr => (IReadOnlyList<IReadOnlyList<Span>>)tr.ChildNodes.Where(c => c.Name is "td" or "th")
                            .Select(c => (IReadOnlyList<Span>)HtmlInlines(c)).ToList()).ToList() ?? []));
                        break;
                    case "script" or "style" or "head" or "title": break;
                    case "#text":
                        var text = HtmlEntity.DeEntitize(child.InnerText).Trim();
                        if (text.Length > 0) blocks.Add(new Paragraph([new Span(text)]));
                        break;
                    default: Walk(child, listLevel, ordered); break;
                }
            }
        }
        void WalkList(HtmlNode list, int level)
        {
            foreach (var li in list.ChildNodes.Where(n => n.Name == "li"))
            {
                blocks.Add(new ListItem(list.Name == "ol", level, HtmlInlines(li, skipLists: true)));
                foreach (var nested in li.ChildNodes.Where(n => n.Name is "ul" or "ol")) WalkList(nested, level + 1);
            }
        }
        Walk(body, 0, null);
        var title = page.DocumentNode.SelectSingleNode("//title")?.InnerText.Trim();
        return new Doc(string.IsNullOrEmpty(title) ? null : HtmlEntity.DeEntitize(title), blocks.Where(b => b is not Paragraph p || Doc.Plain(p.Spans).Trim().Length > 0).ToList());
    }

    private static List<Span> HtmlInlines(HtmlNode node, bool skipLists = false)
    {
        var spans = new List<Span>();
        void Walk(HtmlNode n, bool bold, bool italic, bool code, string? link)
        {
            foreach (var c in n.ChildNodes)
            {
                if (skipLists && c.Name is "ul" or "ol") continue;
                switch (c.Name)
                {
                    case "#text":
                        var t = HtmlEntity.DeEntitize(c.InnerText);
                        t = System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ");
                        if (t.Length > 0) spans.Add(new Span(t, bold, italic, code, link));
                        break;
                    case "b" or "strong": Walk(c, true, italic, code, link); break;
                    case "i" or "em": Walk(c, bold, true, code, link); break;
                    case "code": Walk(c, bold, italic, true, link); break;
                    case "a": Walk(c, bold, italic, code, c.GetAttributeValue("href", null)); break;
                    case "br": spans.Add(new Span(" ", bold, italic, code, link)); break;
                    default: Walk(c, bold, italic, code, link); break;
                }
            }
        }
        Walk(node, false, false, false, null);
        var merged = Doc.Merge(spans);
        if (merged.Count > 0) { merged[0] = merged[0] with { Text = merged[0].Text.TrimStart() }; merged[^1] = merged[^1] with { Text = merged[^1].Text.TrimEnd() }; }
        return merged.Where(s => s.Text.Length > 0).ToList();
    }

    // MARK: DOCX (OpenXML SDK)

    public static Doc Docx(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var word = WordprocessingDocument.Open(stream, false);
        var body = word.MainDocumentPart?.Document?.Body ?? throw new InvalidDataException("The document has no body.");
        var styles = word.MainDocumentPart!.StyleDefinitionsPart?.Styles?.Elements<W.Style>()
            .ToDictionary(s => s.StyleId?.Value ?? "", s => s.StyleName?.Val?.Value ?? "") ?? [];
        var links = word.MainDocumentPart.HyperlinkRelationships.ToDictionary(r => r.Id, r => r.Uri.ToString());
        var blocks = new List<Block>();
        foreach (var element in body.ChildElements)
        {
            if (element is W.Paragraph p)
            {
                var style = p.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "";
                var name = styles.GetValueOrDefault(style, style).ToLowerInvariant();
                var spans = DocxRuns(p, links);
                if (spans.Count == 0) continue;
                if (name.StartsWith("heading", StringComparison.Ordinal) && int.TryParse(name[7..].Trim(), out var level)) blocks.Add(new Heading(Math.Clamp(level, 1, 6), spans));
                else if (name == "title") blocks.Add(new Heading(1, spans));
                else if (p.ParagraphProperties?.NumberingProperties is { } numbering)
                {
                    var ordered = IsOrdered(word, numbering);
                    blocks.Add(new ListItem(ordered, numbering.NumberingLevelReference?.Val?.Value ?? 0, spans));
                }
                else if (name is "quote" or "intense quote") blocks.Add(new Quote(spans));
                else blocks.Add(new Paragraph(spans));
            }
            else if (element is W.Table t)
            {
                blocks.Add(new Table(t.Elements<W.TableRow>().Select(r => (IReadOnlyList<IReadOnlyList<Span>>)r.Elements<W.TableCell>()
                    .Select(c => (IReadOnlyList<Span>)Doc.Merge(c.Elements<W.Paragraph>().SelectMany(cp => DocxRuns(cp, links)))).ToList()).ToList()));
            }
        }
        var title = word.PackageProperties.Title;
        return new Doc(string.IsNullOrWhiteSpace(title) ? null : title, blocks);
    }

    private static bool IsOrdered(WordprocessingDocument word, W.NumberingProperties numbering)
    {
        var numId = numbering.NumberingId?.Val?.Value;
        var levelIndex = numbering.NumberingLevelReference?.Val?.Value ?? 0;
        var part = word.MainDocumentPart?.NumberingDefinitionsPart?.Numbering;
        var instance = part?.Elements<W.NumberingInstance>().FirstOrDefault(n => n.NumberID?.Value == numId);
        var abstractId = instance?.AbstractNumId?.Val?.Value;
        var level = part?.Elements<W.AbstractNum>().FirstOrDefault(a => a.AbstractNumberId?.Value == abstractId)?.Elements<W.Level>()
            .FirstOrDefault(l => l.LevelIndex?.Value == levelIndex);
        var format = level?.NumberingFormat?.Val?.Value;
        return format is not null && format != W.NumberFormatValues.Bullet;
    }

    private static List<Span> DocxRuns(W.Paragraph p, Dictionary<string, string> links)
    {
        var spans = new List<Span>();
        void Run(W.Run r, string? link)
        {
            var props = r.RunProperties;
            bool On(DocumentFormat.OpenXml.OpenXmlLeafElement? e) => e is not null && (e.GetAttributes().All(a => a.LocalName != "val") || e.GetAttributes().Any(a => a.LocalName == "val" && a.Value is "1" or "true" or "on"));
            var bold = On(props?.Bold);
            var italic = On(props?.Italic);
            var code = props?.RunFonts?.Ascii?.Value is { } font && font.Contains("Consolas", StringComparison.OrdinalIgnoreCase) || props?.RunFonts?.Ascii?.Value?.Contains("Courier", StringComparison.OrdinalIgnoreCase) == true;
            foreach (var child in r.ChildElements)
            {
                if (child is W.Text t) spans.Add(new Span(t.Text, bold, italic, code, link));
                else if (child is W.TabChar) spans.Add(new Span("\t", bold, italic, code, link));
                else if (child is W.Break) spans.Add(new Span(" ", bold, italic, code, link));
            }
        }
        foreach (var child in p.ChildElements)
        {
            if (child is W.Run r) Run(r, null);
            else if (child is W.Hyperlink h)
            {
                var link = h.Id?.Value is { } id && links.TryGetValue(id, out var uri) ? uri : h.Anchor?.Value is { } a ? "#" + a : null;
                foreach (var hr in h.Elements<W.Run>()) Run(hr, link);
            }
        }
        return Doc.Merge(spans);
    }

    // MARK: ODT (OpenDocument Text)

    private static readonly XNamespace TextNs = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace TableNs = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace StyleNs = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace FoNs = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static readonly XNamespace XlinkNs = "http://www.w3.org/1999/xlink";

    public static Doc Odt(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("content.xml") ?? throw new InvalidDataException("Not an OpenDocument text.");
        XDocument content;
        using (var s = entry.Open()) content = XDocument.Load(s);
        var styles = new Dictionary<string, (bool Bold, bool Italic, bool Code)>();
        foreach (var st in content.Descendants(StyleNs + "style"))
        {
            var props = st.Element(StyleNs + "text-properties");
            var name = (string?)st.Attribute(StyleNs + "name");
            if (name is null || props is null) continue;
            styles[name] = ((string?)props.Attribute(FoNs + "font-weight") == "bold", (string?)props.Attribute(FoNs + "font-style") == "italic",
                            ((string?)props.Attribute(StyleNs + "font-name"))?.Contains("Mono", StringComparison.OrdinalIgnoreCase) == true);
        }
        var blocks = new List<Block>();
        var body = content.Descendants(XName.Get("text", "urn:oasis:names:tc:opendocument:xmlns:office:1.0")).FirstOrDefault()
                   ?? throw new InvalidDataException("The document has no text body.");
        void Walk(XElement container, int level)
        {
            foreach (var e in container.Elements())
            {
                if (e.Name == TextNs + "h") blocks.Add(new Heading((int?)e.Attribute(TextNs + "outline-level") ?? 1, OdtSpans(e, styles)));
                else if (e.Name == TextNs + "p") { var spans = OdtSpans(e, styles); if (spans.Count > 0) blocks.Add(new Paragraph(spans)); }
                else if (e.Name == TextNs + "list")
                {
                    var ordered = ((string?)e.Attribute(TextNs + "style-name"))?.Contains("Numbering", StringComparison.OrdinalIgnoreCase) == true;
                    foreach (var item in e.Elements(TextNs + "list-item"))
                    {
                        var para = item.Elements().FirstOrDefault(x => x.Name == TextNs + "p" || x.Name == TextNs + "h");
                        if (para is not null) blocks.Add(new ListItem(ordered, level, OdtSpans(para, styles)));
                        foreach (var nested in item.Elements(TextNs + "list")) Walk(new XElement("wrap", nested), level + 1);
                    }
                }
                else if (e.Name == TableNs + "table")
                {
                    blocks.Add(new Table(e.Descendants(TableNs + "table-row").Select(r => (IReadOnlyList<IReadOnlyList<Span>>)r.Elements(TableNs + "table-cell")
                        .Select(c => (IReadOnlyList<Span>)Doc.Merge(c.Elements(TextNs + "p").SelectMany(p => OdtSpans(p, styles)))).ToList()).ToList()));
                }
                else if (e.Name == TextNs + "section") Walk(e, level);
            }
        }
        Walk(body, 0);
        return new Doc(null, blocks);
    }

    private static List<Span> OdtSpans(XElement paragraph, Dictionary<string, (bool Bold, bool Italic, bool Code)> styles)
    {
        var spans = new List<Span>();
        void Walk(XElement e, bool bold, bool italic, bool code, string? link)
        {
            foreach (var node in e.Nodes())
            {
                if (node is XText t) spans.Add(new Span(t.Value, bold, italic, code, link));
                else if (node is XElement x)
                {
                    if (x.Name == TextNs + "span")
                    {
                        var s = styles.GetValueOrDefault((string?)x.Attribute(TextNs + "style-name") ?? "");
                        Walk(x, bold || s.Bold, italic || s.Italic, code || s.Code, link);
                    }
                    else if (x.Name == TextNs + "a") Walk(x, bold, italic, code, (string?)x.Attribute(XlinkNs + "href"));
                    else if (x.Name == TextNs + "s") spans.Add(new Span(new string(' ', (int?)x.Attribute(TextNs + "c") ?? 1), bold, italic, code, link));
                    else if (x.Name == TextNs + "tab") spans.Add(new Span("\t", bold, italic, code, link));
                    else if (x.Name == TextNs + "line-break") spans.Add(new Span(" ", bold, italic, code, link));
                    else Walk(x, bold, italic, code, link);
                }
            }
        }
        Walk(paragraph, false, false, false, null);
        return Doc.Merge(spans);
    }

    // MARK: RTF

    /// <summary>Reads text, paragraphs, bold and italic from RTF (fonts, colours and pictures are skipped).</summary>
    public static Doc Rtf(string rtf)
    {
        if (!rtf.StartsWith("{\\rtf", StringComparison.Ordinal)) throw new InvalidDataException("Not an RTF document.");
        var blocks = new List<Block>();
        var current = new List<Span>();
        var stack = new Stack<(bool Bold, bool Italic, bool Skip, int Uc)>();
        bool bold = false, italic = false, skip = false;
        int uc = 1, pendingSkip = 0, fontSize = 24, maxSize = 24;
        var codePage = 1252;
        var text = new StringBuilder();
        var cells = new List<IReadOnlyList<Span>>();
        var rows = new List<IReadOnlyList<IReadOnlyList<Span>>>();
        void Flush()
        {
            if (text.Length > 0) { current.Add(new Span(text.ToString(), bold, italic)); text.Clear(); }
        }
        void EndTable()
        {
            if (rows.Count > 0) blocks.Add(new Table(rows.ToList()));
            rows.Clear();
        }
        void EndParagraph()
        {
            Flush();
            if (current.Count == 0 || Doc.Plain(current).Trim().Length == 0) { current.Clear(); EndTable(); return; }
            EndTable();
            var spans = Doc.Merge(current);
            if (spans.Count > 0 && Doc.Plain(spans).Trim().Length > 0)
                blocks.Add(maxSize >= 32 && spans.All(s => s.Bold) ? new Heading(maxSize >= 40 ? 1 : 2, spans) : new Paragraph(spans));
            current.Clear();
            maxSize = fontSize;
        }
        for (var i = 0; i < rtf.Length; i++)
        {
            var c = rtf[i];
            if (c == '{') { Flush(); stack.Push((bold, italic, skip, uc)); pendingSkip = 0; continue; }
            if (c == '}') { Flush(); if (stack.Count > 0) (bold, italic, skip, uc) = stack.Pop(); pendingSkip = 0; continue; }
            if (c == '\\')
            {
                if (i + 1 >= rtf.Length) break;
                var next = rtf[i + 1];
                if (next is '\\' or '{' or '}') { if (!skip) { if (pendingSkip > 0) pendingSkip--; else text.Append(next); } i++; continue; }
                if (next == '*') { skip = true; i++; continue; }
                if (next == '\'')
                {
                    var hex = rtf.Substring(i + 2, 2);
                    i += 3;
                    if (pendingSkip > 0) { pendingSkip--; continue; }
                    if (!skip) text.Append(Encoding.GetEncoding(codePage).GetString([byte.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture)]));
                    continue;
                }
                if (!char.IsLetter(next)) { if (next == '~' && !skip) text.Append(' '); i++; continue; }
                var j = i + 1;
                while (j < rtf.Length && char.IsLetter(rtf[j])) j++;
                var word = rtf[(i + 1)..j];
                var k = j;
                if (k < rtf.Length && (rtf[k] == '-' || char.IsDigit(rtf[k]))) { k++; while (k < rtf.Length && char.IsDigit(rtf[k])) k++; }
                int? param = k > j ? int.Parse(rtf[j..k], CultureInfo.InvariantCulture) : null;
                if (k < rtf.Length && rtf[k] == ' ') k++;
                i = k - 1;
                switch (word)
                {
                    case "fonttbl" or "colortbl" or "stylesheet" or "info" or "pict" or "header" or "footer" or "listtable" or "listoverridetable" or "generator" or "xmlnstbl" or "rsidtbl":
                        skip = true; break;
                    case "par" or "line": if (!skip) EndParagraph(); break;
                    case "cell": if (!skip) { Flush(); cells.Add(Doc.Merge(current)); current.Clear(); } break;
                    case "row": if (!skip) { rows.Add(cells.ToList()); cells.Clear(); } break;
                    case "tab": if (!skip) text.Append('\t'); break;
                    case "b": Flush(); bold = param != 0; break;
                    case "i": Flush(); italic = param != 0; break;
                    case "plain": Flush(); bold = italic = false; break;
                    case "fs": fontSize = param ?? 24; maxSize = Math.Max(maxSize, fontSize); break;
                    case "uc": uc = param ?? 1; break;
                    case "ansicpg": codePage = param ?? 1252; break;
                    case "u":
                        if (skip) break;   // ignored groups must not swallow visible characters later
                        if (param is { } u) text.Append((char)(u < 0 ? u + 65536 : u));
                        pendingSkip = uc;
                        break;
                }
                continue;
            }
            if (c is '\r' or '\n') continue;
            if (skip) continue;
            if (pendingSkip > 0) { pendingSkip--; continue; }
            text.Append(c);
        }
        EndParagraph();
        EndTable();
        return new Doc(null, blocks);
    }
}
