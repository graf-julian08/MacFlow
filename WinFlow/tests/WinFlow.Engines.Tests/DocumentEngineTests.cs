using System.IO.Compression;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using WinFlow.Core.Files;
using WinFlow.Engines.Documents;
using Xunit;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace WinFlow.Engines.Tests;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public class DocumentEngineTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-docs-").FullName;
    private static readonly DocumentEngine Engine = new();
    public void Dispose() => TestDirectory.Delete(dir);

    private const string Md = """
        # Jahresbericht Größe

        Ein **wichtiger** Satz mit *Betonung* und einem [Link](https://example.com/ä).

        ## Liste

        - Äpfel
        - Birnen
            - Grüne Birnen
        1. Erstens
        2. Zweitens

        > Ein Zitat über Straßen.

        | Artikel | Menge |
        | --- | --- |
        | Kirschen | 250 |
        """;

    private string Fixture(string format)
    {
        var path = Path.Combine(dir, "bericht." + format);
        switch (format)
        {
            case "md": File.WriteAllText(path, Md); break;
            case "txt": File.WriteAllText(path, "Jahresbericht Größe\n\nEin wichtiger Satz mit Betonung.\n\nZweiter Absatz über Straßen.\n"); break;
            case "html":
                File.WriteAllText(path, """
                    <html><head><title>Bericht</title><style>p{color:red}</style></head><body>
                    <h1>Jahresbericht Größe</h1><p>Ein <b>wichtiger</b> Satz mit <i>Betonung</i> und <a href="https://example.com">Link</a>.</p>
                    <ul><li>Äpfel</li><li>Birnen<ul><li>Grüne Birnen</li></ul></li></ul><ol><li>Erstens</li><li>Zweitens</li></ol>
                    <table><tr><th>Artikel</th><th>Menge</th></tr><tr><td>Kirschen</td><td>250</td></tr></table>
                    <script>alert('x')</script></body></html>
                    """);
                break;
            case "docx":
                using (var word = WordprocessingDocument.Create(path, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
                {
                    var main = word.AddMainDocumentPart();
                    main.Document = new W.Document(new W.Body(
                        new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = "Heading1" }), new W.Run(new W.Text("Jahresbericht Größe"))),
                        new W.Paragraph(new W.Run(new W.Text("Ein ") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve }),
                                        new W.Run(new W.RunProperties(new W.Bold()), new W.Text("wichtiger")),
                                        new W.Run(new W.Text(" Satz über Straßen.") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve })),
                        new W.Table(new W.TableRow(new W.TableCell(new W.Paragraph(new W.Run(new W.Text("Artikel")))), new W.TableCell(new W.Paragraph(new W.Run(new W.Text("Menge"))))),
                                    new W.TableRow(new W.TableCell(new W.Paragraph(new W.Run(new W.Text("Kirschen")))), new W.TableCell(new W.Paragraph(new W.Run(new W.Text("250"))))))));
                    var styles = new W.Styles(new W.Style(new W.StyleName { Val = "heading 1" }) { Type = W.StyleValues.Paragraph, StyleId = "Heading1" });
                    main.AddNewPart<StyleDefinitionsPart>().Styles = styles;
                }
                break;
            case "odt":
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
                {
                    using (var w = new StreamWriter(zip.CreateEntry("mimetype", CompressionLevel.NoCompression).Open())) w.Write("application/vnd.oasis.opendocument.text");
                    using (var w = new StreamWriter(zip.CreateEntry("content.xml").Open()))
                        w.Write("""
                            <?xml version="1.0" encoding="UTF-8"?>
                            <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0"
                              xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0" xmlns:fo="urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0" office:version="1.3">
                              <office:automatic-styles><style:style style:name="T1" style:family="text"><style:text-properties fo:font-weight="bold"/></style:style></office:automatic-styles>
                              <office:body><office:text>
                                <text:h text:outline-level="1">Jahresbericht Größe</text:h>
                                <text:p>Ein <text:span text:style-name="T1">wichtiger</text:span> Satz über Straßen.</text:p>
                                <text:list><text:list-item><text:p>Äpfel</text:p></text:list-item><text:list-item><text:p>Birnen</text:p></text:list-item></text:list>
                              </office:text></office:body></office:document-content>
                            """);
                }
                break;
            case "rtf":
                File.WriteAllText(path, @"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0 Arial;}}{\colortbl;\red255\green0\blue0;}\fs44\b Jahresbericht Gr\'f6\'dfe\b0\fs22\par Ein {\b wichtiger} Satz \u252?ber Stra\'dfen.\par}");
                break;
        }
        return path;
    }

    public static IEnumerable<object[]> Routes() => Engine.Routes.Select(r => new object[] { r.From, r.To });

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task EveryRouteKeepsAllWords(string from, string to)
    {
        var source = FileClassifier.Classify(Fixture(from));
        Assert.Equal(from, source.Format!.Id);
        var route = Engine.Routes.Single(r => r.From == from && r.To == to);
        var output = Assert.Single((await Engine.ConvertAsync(source, route, ConversionOptions.Default, null, default)).Files);
        Assert.Equal(to, FileClassifier.Classify(output).Format!.Id);
        var text = to == "pdf" ? PdfEngine.ExtractText(File.ReadAllBytes(output)) : DocReaders.Read(output, to).AllText();
        Assert.Contains("Größe", text);
        Assert.Contains("wichtiger", text);
        if (to == "docx") AssertValidDocx(output);
        if (to == "odt") AssertValidOdt(output);
    }

    private static void AssertValidDocx(string path)
    {
        using var word = WordprocessingDocument.Open(path, false);
        var errors = new OpenXmlValidator().Validate(word).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors.Take(5).Select(e => $"{e.Path?.XPath}: {e.Description}")));
    }

    private static void AssertValidOdt(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        Assert.Equal("mimetype", zip.Entries[0].FullName);
        Assert.Equal(zip.Entries[0].Length, zip.Entries[0].CompressedLength);   // stored, not compressed
        Assert.NotNull(zip.GetEntry("META-INF/manifest.xml"));
        using var s = zip.GetEntry("content.xml")!.Open();
        System.Xml.Linq.XDocument.Load(s);
    }

    [Theory]
    [InlineData("docx")] [InlineData("odt")] [InlineData("html")] [InlineData("html→md")]
    public async Task StructureSurvivesFromMarkdown(string target)
    {
        var source = FileClassifier.Classify(Fixture("md"));
        var to = target.Split('→')[0];
        var output = (await Engine.ConvertAsync(source, Engine.Routes.Single(r => r.From == "md" && r.To == to), ConversionOptions.Default, null, default)).Files[0];
        if (target.Contains('→'))
        {
            // Round trip back to Markdown through the second engine route.
            output = (await Engine.ConvertAsync(FileClassifier.Classify(output), Engine.Routes.Single(r => r.From == "html" && r.To == "md"), ConversionOptions.Default, null, default)).Files[0];
            to = "md";
        }
        var doc = DocReaders.Read(output, to);
        var headings = doc.Blocks.OfType<Heading>().ToList();
        Assert.Equal((1, "Jahresbericht Größe"), (headings[0].Level, Doc.Plain(headings[0].Spans)));
        Assert.Equal(2, headings[1].Level);
        var items = doc.Blocks.OfType<ListItem>().ToList();
        Assert.Equal(["Äpfel", "Birnen", "Grüne Birnen", "Erstens", "Zweitens"], items.Select(i => Doc.Plain(i.Spans)));
        Assert.Equal([false, false, false, true, true], items.Select(i => i.Ordered));
        Assert.Equal(1, items[2].Level);
        var table = doc.Blocks.OfType<Table>().Single();
        Assert.Equal("Kirschen", Doc.Plain(table.Rows[1][0]));
        var paragraph = doc.Blocks.OfType<Paragraph>().First();
        Assert.Contains(paragraph.Spans, s => s.Text == "wichtiger" && s.Bold);
        Assert.Contains(paragraph.Spans, s => s.Text == "Betonung" && s.Italic);
        Assert.Contains(paragraph.Spans, s => s.Link?.StartsWith("https://example.com", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void RtfReaderHandlesUnicodeAndCodePage()
    {
        var doc = DocReaders.Read(Fixture("rtf"), "rtf");
        Assert.Equal("Jahresbericht Größe", Doc.Plain(((Heading)doc.Blocks[0]).Spans));
        Assert.Contains("über Straßen", doc.AllText());
        Assert.Contains(((Paragraph)doc.Blocks[1]).Spans, s => s.Text == "wichtiger" && s.Bold);
    }

    [Fact]
    public void HtmlScriptsAndStylesAreIgnored()
    {
        var doc = DocReaders.Read(Fixture("html"), "html");
        Assert.DoesNotContain("alert", doc.AllText());
        Assert.DoesNotContain("color:red", doc.AllText());
        Assert.Equal("Bericht", doc.Title);
    }

    [Fact]
    public async Task EmptyDocumentIsRefused()
    {
        var empty = Path.Combine(dir, "empty.md");
        File.WriteAllText(empty, "\n\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => Engine.ConvertAsync(FileClassifier.Classify(empty), Engine.Routes.Single(r => r.From == "md" && r.To == "docx"), ConversionOptions.Default, null, default));
        Assert.Single(Directory.GetFiles(dir));
    }

    [Fact]
    public void WordCheckFindsLostText()
    {
        var path = Path.Combine(dir, "short.txt");
        File.WriteAllText(path, "only one word");
        Assert.NotNull(DocumentEngine.Verify(path, "txt", DocumentEngine.Words("only one word and more")));
        Assert.Null(DocumentEngine.Verify(path, "txt", DocumentEngine.Words("one word")));
    }
}
