using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using WinFlow.Core.Files;

namespace WinFlow.Engines.Tools;

/// <summary>Pretty-print and minify for JSON and XML.</summary>
public static class DataTools
{
    public static Task<string> ReformatAsync(ClassifiedFile file, bool pretty, CancellationToken ct = default) => Task.Run(async () =>
    {
        var id = file.Format?.Id ?? "";
        var text = DataEngine.ReadText(file.Path);
        string result = id switch
        {
            "json" => (JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })
                       ?? throw new InvalidDataException("The JSON document is empty."))
                      .ToJsonString(new JsonSerializerOptions { WriteIndented = pretty, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + (pretty ? "\n" : ""),
            "xml" => Xml(text, pretty),
            _ => throw new NotSupportedException("Only JSON and XML can be reformatted."),
        };
        return await SafeOutput.PublishAsync(Path.GetDirectoryName(Path.GetFullPath(file.Path))!, OutputPaths.BaseName(file.Path) + (pretty ? "-pretty" : "-min"),
            file.Format!.PrimaryExtension, (temp, c) => File.WriteAllTextAsync(temp, result, new UTF8Encoding(false), c),
            (temp, _) => Task.FromResult(DataEngine.Verify(temp, id)), ct);
    }, ct);

    private static string Xml(string text, bool pretty)
    {
        var doc = XDocument.Parse(text, pretty ? LoadOptions.None : LoadOptions.PreserveWhitespace);
        var settings = new XmlWriterSettings { Indent = pretty, OmitXmlDeclaration = doc.Declaration is null, Encoding = new UTF8Encoding(false), NewLineOnAttributes = false };
        if (!pretty)
        {
            foreach (var node in doc.DescendantNodes().OfType<XText>().Where(t => string.IsNullOrWhiteSpace(t.Value) && t is not XCData).ToList()) node.Remove();
        }
        var sb = new StringBuilder();
        using (var writer = XmlWriter.Create(new StringWriter(sb), settings)) doc.Save(writer);
        // StringWriter reports UTF-16; the file is written as UTF-8.
        return sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"") + (pretty ? "\n" : "");
    }
}

/// <summary>Extract and test archives safely.</summary>
public static class ArchiveTools
{
    /// <summary>Everything into a new folder named after the archive.</summary>
    public static Task<string> ExtractAsync(ClassifiedFile file, CancellationToken ct = default) => Task.Run(async () =>
    {
        var name = OutputPaths.BaseName(file.Path);
        var count = 0;
        return await SafeOutput.PublishAsync(Path.GetDirectoryName(Path.GetFullPath(file.Path))!, name, "", (temp, c) =>
        {
            Directory.CreateDirectory(temp);
            ArchiveEngine.Extract(file.Path, file.Format!.Id, temp, c);
            count = Directory.EnumerateFiles(temp, "*", SearchOption.AllDirectories).Count();
            return Task.CompletedTask;
        }, (temp, _) => Task.FromResult(count > 0 || Directory.EnumerateFileSystemEntries(temp).Any() ? null : "The archive is empty."), ct);
    }, ct);

    /// <summary>Reads every entry completely (CRC checks included); no file is written.</summary>
    public static Task<(int Files, long Bytes)> TestAsync(ClassifiedFile file, CancellationToken ct = default) => Task.Run(() =>
    {
        var scratch = Directory.CreateTempSubdirectory("winflow-test-");
        try
        {
            ArchiveEngine.Extract(file.Path, file.Format!.Id, scratch.FullName, ct);
            var files = Directory.EnumerateFiles(scratch.FullName, "*", SearchOption.AllDirectories).Select(p => new FileInfo(p)).ToList();
            return (files.Count, files.Sum(f => f.Length));
        }
        finally
        {
            try { scratch.Delete(recursive: true); } catch (IOException) { }
        }
    }, ct);
}

/// <summary>Shift all subtitle times.</summary>
public static class SubtitleTools
{
    public static Task<string> ShiftAsync(ClassifiedFile file, TimeSpan offset, CancellationToken ct = default) => Task.Run(async () =>
    {
        var format = file.Format?.Id ?? throw new NotSupportedException();
        if (format is not ("srt" or "vtt" or "sbv")) throw new NotSupportedException("Shift works on SRT, VTT and SBV.");
        var cues = SubtitleEngine.Shift(SubtitleEngine.Parse(DataEngine.ReadText(file.Path), format), offset);
        if (cues.Count == 0) throw new InvalidDataException("No subtitles are left after shifting.");
        var text = SubtitleEngine.Write(cues, format);
        return await SafeOutput.PublishAsync(Path.GetDirectoryName(Path.GetFullPath(file.Path))!, OutputPaths.BaseName(file.Path) + "-shifted", file.Format.PrimaryExtension,
            (temp, c) => File.WriteAllTextAsync(temp, text, new UTF8Encoding(false), c),
            (temp, _) => Task.FromResult(SubtitleEngine.Parse(File.ReadAllText(temp), format).Count == cues.Count ? null : "Cues were lost."), ct);
    }, ct);
}
