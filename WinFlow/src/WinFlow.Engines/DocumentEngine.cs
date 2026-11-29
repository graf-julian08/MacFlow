using System.Text.RegularExpressions;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;
using WinFlow.Engines.Documents;

namespace WinFlow.Engines;

/// <summary>
/// Text documents: TXT, Markdown, HTML, Word (DOCX), OpenDocument (ODT), RTF,
/// and PDF output. Documents go through a common model (headings, lists,
/// tables, bold/italic, links); what it cannot carry is stated. Every
/// result is read back and must contain all words of the source.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed partial class DocumentEngine : IConverter
{
    public string Name => "WinFlow documents (Markdig, Open XML SDK, PdfPig)";

    private static readonly string[] Formats = ["txt", "md", "html", "docx", "odt", "rtf"];

    public IReadOnlyList<ConversionRoute> Routes { get; } = Formats.SelectMany(from =>
        Formats.Append("pdf").Where(to => to != from).Select(to => Route(from, to))).ToList();

    private static ConversionRoute Route(string from, string to)
    {
        if (to == "pdf") return new(from, to, SupportStatus.Limited, "documents", "Simple layout: text, headings, lists and tables; no pictures or fonts from the source.");
        if (to == "txt" && from != "txt") return new(from, to, SupportStatus.Limited, "documents", "Text only; formatting is removed.");
        return from switch
        {
            "txt" or "md" => new(from, to, SupportStatus.Verified, "documents"),
            "html" => new(from, to, SupportStatus.Limited, "documents", "Styles, scripts, pictures and page layout are not kept."),
            _ => new(from, to, SupportStatus.Limited, "documents", "Fonts, colours, pictures and page layout are not kept; text, headings, lists and tables are."),
        };
    }

    public Task<ConversionOutput> ConvertAsync(ClassifiedFile file, ConversionRoute route, ConversionOptions options,
                                               IProgress<double>? progress, CancellationToken cancellation) => Task.Run(async () =>
    {
        var doc = DocReaders.Read(file.Path, route.From);
        if (doc.Blocks.Count == 0 || doc.AllText().Trim().Length == 0) throw new InvalidDataException("The document contains no text.");
        cancellation.ThrowIfCancellationRequested();
        var expected = Words(doc.AllText());
        var path = await SafeOutput.PublishAsync(ConversionCatalog.OutputDirectory(file, options), OutputPaths.BaseName(file.Path),
            FormatRegistry.Require(route.To).PrimaryExtension,
            (temp, _) => { DocWriters.Write(doc, route.To, temp); return Task.CompletedTask; },
            (temp, _) => Task.FromResult(Verify(temp, route.To, expected)), cancellation);
        return new ConversionOutput([path], route.Note);
    }, cancellation);

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordPattern();

    internal static Dictionary<string, int> Words(string text) =>
        WordPattern().Matches(text).GroupBy(m => m.Value.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>The result must contain every word of the source, at least as often.</summary>
    internal static string? Verify(string path, string format, Dictionary<string, int> expected)
    {
        string text;
        try
        {
            text = format switch
            {
                "pdf" => PdfEngine.ExtractText(File.ReadAllBytes(path)),
                _ => DocReaders.Read(path, format).AllText(),
            };
        }
        catch (Exception e)
        {
            return "The result could not be read back: " + e.Message;
        }
        var actual = Words(text);
        var missing = expected.Where(kv => actual.GetValueOrDefault(kv.Key) < kv.Value).Select(kv => kv.Key).Take(5).ToList();
        return missing.Count == 0 ? null : "Text was lost: " + string.Join(", ", missing);
    }
}
