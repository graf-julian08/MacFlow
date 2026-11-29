using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using ClosedXML.Excel;
using ExcelDataReader;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;
using YamlDotNet.RepresentationModel;

namespace WinFlow.Engines;

/// <summary>
/// Structured data and tables: JSON, YAML, XML, property lists (XML), CSV,
/// TSV, HTML tables, Excel (XLSX/XLS read, XLSX write). Every result is
/// parsed again before it is published.
/// </summary>
public sealed class DataEngine : IConverter
{
    public string Name => "WinFlow data engine";

    public IReadOnlyList<ConversionRoute> Routes { get; } =
    [
        new("json", "yaml", SupportStatus.Verified, "data"),
        new("json", "xml", SupportStatus.Limited, "data", "XML has no arrays or types: lists become repeated elements."),
        new("json", "csv", SupportStatus.Limited, "data", "Only an array of objects becomes a table; nested values are written as JSON."),
        new("yaml", "json", SupportStatus.Verified, "data"),
        new("yaml", "xml", SupportStatus.Limited, "data", "XML has no arrays or types: lists become repeated elements."),
        new("xml", "json", SupportStatus.Limited, "data", "Attributes become \"@name\" keys; mixed content is simplified."),
        new("xml", "yaml", SupportStatus.Limited, "data", "Attributes become \"@name\" keys; mixed content is simplified."),
        new("plist", "json", SupportStatus.Limited, "data", "Dates and binary data become text."),
        new("plist", "yaml", SupportStatus.Limited, "data", "Dates and binary data become text."),
        new("plist", "xml", SupportStatus.Limited, "data", "Dates and binary data become text."),
        new("csv", "tsv", SupportStatus.Verified, "data"),
        new("csv", "json", SupportStatus.Verified, "data"),
        new("csv", "html", SupportStatus.Verified, "data"),
        new("csv", "xlsx", SupportStatus.Verified, "data"),
        new("tsv", "csv", SupportStatus.Verified, "data"),
        new("tsv", "json", SupportStatus.Verified, "data"),
        new("tsv", "html", SupportStatus.Verified, "data"),
        new("tsv", "xlsx", SupportStatus.Verified, "data"),
        new("xlsx", "csv", SupportStatus.Limited, "data", "Values only: formulas, formatting and charts are not kept. One file per sheet."),
        new("xlsx", "tsv", SupportStatus.Limited, "data", "Values only: formulas, formatting and charts are not kept. One file per sheet."),
        new("xlsx", "json", SupportStatus.Limited, "data", "Values only: formulas, formatting and charts are not kept."),
        new("xlsx", "html", SupportStatus.Limited, "data", "Values only: formulas, formatting and charts are not kept."),
        // XLS (Excel 97) can be read by ExcelDataReader, but is not offered until
        // it is covered by a test with a real Excel 97 file (see docs/KNOWN_LIMITATIONS.md).
    ];

    static DataEngine() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);   // XLS code pages

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public Task<ConversionOutput> ConvertAsync(ClassifiedFile file, ConversionRoute route, ConversionOptions options,
                                               IProgress<double>? progress, CancellationToken cancellation) => Task.Run(async () =>
    {
        var dir = ConversionCatalog.OutputDirectory(file, options);
        var name = OutputPaths.BaseName(file.Path);
        var ext = FormatRegistry.Require(route.To).PrimaryExtension;
        if (route.From is "xlsx" or "xls")
        {
            var sheets = ReadWorkbook(file.Path, route.From);
            if (route.To is "csv" or "tsv" && sheets.Count > 1)
            {
                // One file per sheet, in a new folder "Book (CSV)".
                var folder = await SafeOutput.PublishAsync(dir, $"{name} ({route.To.ToUpperInvariant()})", "",
                    (temp, _) =>
                    {
                        Directory.CreateDirectory(temp);
                        foreach (var (sheet, rows) in sheets)
                            File.WriteAllText(OutputPaths.Unique(temp, sheet, ext), Delimited(rows, route.To == "csv" ? ',' : '\t'), new UTF8Encoding(true));
                        return Task.CompletedTask;
                    },
                    (temp, _) => Task.FromResult(Directory.GetFiles(temp).Length == sheets.Count ? null : "Not every sheet was written."),
                    cancellation);
                return new ConversionOutput([folder], route.Note);
            }
            return await Publish(dir, name, ext, route, temp => WriteTable(temp, route.To, sheets), cancellation);
        }
        if (route.From is "csv" or "tsv")
        {
            var rows = ParseDelimited(ReadText(file.Path), route.From == "csv" ? ',' : '\t');
            if (rows.Count == 0) throw new InvalidDataException("The table is empty.");
            return await Publish(dir, name, ext, route, temp => WriteTable(temp, route.To, [(name, rows)]), cancellation);
        }
        var tree = route.From switch
        {
            "json" => JsonNode.Parse(ReadText(file.Path), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })
                      ?? throw new InvalidDataException("The JSON document is empty."),
            "yaml" => YamlToJson(ReadText(file.Path)),
            "xml" => XmlToJson(XDocument.Parse(ReadText(file.Path))),
            "plist" => PlistToJson(XDocument.Parse(ReadText(file.Path))),
            _ => throw new NotSupportedException(route.From),
        };
        return await Publish(dir, name, ext, route, temp =>
        {
            File.WriteAllText(temp, route.To switch
            {
                "json" => tree.ToJsonString(Pretty) + "\n",
                "yaml" => JsonToYaml(tree),
                "xml" => JsonToXml(tree, name),
                "csv" => Delimited(JsonToRows(tree), ','),
                _ => throw new NotSupportedException(route.To),
            }, new UTF8Encoding(route.To == "csv"));
        }, cancellation);
    }, cancellation);

    private static async Task<ConversionOutput> Publish(string dir, string name, string ext, ConversionRoute route, Action<string> write, CancellationToken ct)
    {
        var path = await SafeOutput.PublishAsync(dir, name, ext, (temp, _) => { write(temp); return Task.CompletedTask; },
            (temp, _) => Task.FromResult(Verify(temp, route.To)), ct);
        return new ConversionOutput([path], route.Note);
    }

    // MARK: Verification — parse the result again.

    internal static string? Verify(string path, string format)
    {
        try
        {
            switch (format)
            {
                case "json": using (JsonDocument.Parse(File.ReadAllText(path))) { } break;
                case "yaml": new YamlStream().Load(new StringReader(File.ReadAllText(path))); break;
                case "xml": XDocument.Parse(File.ReadAllText(path)); break;
                case "csv": if (ParseDelimited(ReadText(path), ',').Count == 0) return "The table is empty."; break;
                case "tsv": if (ParseDelimited(ReadText(path), '\t').Count == 0) return "The table is empty."; break;
                case "html": if (!File.ReadAllText(path).Contains("<table", StringComparison.Ordinal)) return "No table was written."; break;
                case "xlsx":
                    using (var stream = File.OpenRead(path))
                    using (var wb = new XLWorkbook(stream))
                    {
                        if (!wb.Worksheets.Any()) return "The workbook has no sheet.";
                    }
                    break;
            }
            return null;
        }
        catch (Exception e) when (e is JsonException or YamlDotNet.Core.YamlException or XmlException or IOException or InvalidDataException)
        {
            return "The result is not valid " + format.ToUpperInvariant() + ": " + e.Message;
        }
    }

    // MARK: Text

    /// <summary>Reads text with BOM detection; UTF-8 by default, Windows-1252 when not valid UTF-8.</summary>
    internal static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true);
        try
        {
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }

    // MARK: Delimited tables (RFC 4180)

    internal static List<List<string>> ParseDelimited(string text, char separator)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
            }
            else if (c == '"' && field.Length == 0) quoted = true;
            else if (c == separator) { row.Add(field.ToString()); field.Clear(); }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString());
                field.Clear();
                if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
                row = [];
            }
            else field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
        }
        return rows;
    }

    internal static string Delimited(IReadOnlyList<IReadOnlyList<string>> rows, char separator)
    {
        string Quote(string v) => v.IndexOfAny([separator, '"', '\n', '\r']) >= 0 || v.StartsWith(' ') || v.EndsWith(' ')
            ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        return string.Join("\r\n", rows.Select(r => string.Join(separator, r.Select(Quote)))) + "\r\n";
    }

    private static void WriteTable(string temp, string to, IReadOnlyList<(string Sheet, List<List<string>> Rows)> sheets)
    {
        switch (to)
        {
            case "csv":
            case "tsv":
                File.WriteAllText(temp, Delimited(sheets[0].Rows, to == "csv" ? ',' : '\t'), new UTF8Encoding(true));
                break;
            case "json":
            {
                JsonNode Sheet(List<List<string>> rows) => RowsToJson(rows);
                JsonNode node = sheets.Count == 1 ? Sheet(sheets[0].Rows) : new JsonObject(sheets.Select(s => KeyValuePair.Create(s.Sheet, (JsonNode?)Sheet(s.Rows))));
                File.WriteAllText(temp, node.ToJsonString(Pretty) + "\n", new UTF8Encoding(false));
                break;
            }
            case "html":
                File.WriteAllText(temp, Html(sheets), new UTF8Encoding(false));
                break;
            case "xlsx":
            {
                using var workbook = new XLWorkbook();
                foreach (var (sheet, rows) in sheets)
                {
                    var ws = workbook.Worksheets.Add(SheetName(sheet, workbook));
                    for (var r = 0; r < rows.Count; r++)
                    for (var c = 0; c < rows[r].Count; c++)
                        ws.Cell(r + 1, c + 1).Value = CellValue(rows[r][c]);
                    if (rows.Count > 0) ws.Row(1).Style.Font.Bold = true;
                    ws.Columns().AdjustToContents(1, Math.Min(rows.Count, 200));
                }
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) workbook.SaveAs(stream);
                break;
            }
            default:
                throw new NotSupportedException(to);
        }
    }

    private static string SheetName(string name, XLWorkbook workbook)
    {
        var clean = new string(name.Where(c => !"[]:*?/\\".Contains(c)).ToArray());
        clean = clean.Length == 0 ? "Sheet" : clean[..Math.Min(31, clean.Length)];
        var candidate = clean;
        for (var i = 2; workbook.Worksheets.Contains(candidate); i++) candidate = $"{clean[..Math.Min(27, clean.Length)]} {i}";
        return candidate;
    }

    /// <summary>Numbers stay numbers in Excel; everything else is text (no date guessing).</summary>
    private static XLCellValue CellValue(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && !text.StartsWith('0') || text == "0"
            ? number : text;

    private static JsonNode RowsToJson(List<List<string>> rows)
    {
        var array = new JsonArray();
        if (rows.Count == 0) return array;
        var header = rows[0].Select((h, i) => string.IsNullOrWhiteSpace(h) ? $"Column {i + 1}" : h).ToList();
        foreach (var row in rows.Skip(1))
        {
            var obj = new JsonObject();
            for (var i = 0; i < header.Count; i++)
            {
                var key = header[i];
                while (obj.ContainsKey(key)) key += "_";
                obj[key] = i < row.Count ? row[i] : "";
            }
            array.Add(obj);
        }
        return array;
    }

    private static string Html(IReadOnlyList<(string Sheet, List<List<string>> Rows)> sheets)
    {
        var sb = new StringBuilder("<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><title>")
            .Append(Encode(sheets[0].Sheet))
            .Append("</title><style>body{font-family:'Segoe UI',sans-serif}table{border-collapse:collapse;margin-bottom:24px}th,td{border:1px solid #ccc;padding:4px 8px;text-align:left}th{background:#f3f3f3}</style></head><body>\n");
        foreach (var (sheet, rows) in sheets)
        {
            if (sheets.Count > 1) sb.Append("<h2>").Append(Encode(sheet)).Append("</h2>\n");
            sb.Append("<table>\n");
            for (var r = 0; r < rows.Count; r++)
            {
                var cell = r == 0 ? "th" : "td";
                sb.Append("<tr>");
                foreach (var v in rows[r]) sb.Append('<').Append(cell).Append('>').Append(Encode(v)).Append("</").Append(cell).Append('>');
                sb.Append("</tr>\n");
            }
            sb.Append("</table>\n");
        }
        return sb.Append("</body></html>\n").ToString();
    }

    /// <summary>Escapes only what HTML requires, so umlauts and other text stay readable.</summary>
    private static string Encode(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    // MARK: Excel

    private static List<(string, List<List<string>>)> ReadWorkbook(string path, string format)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = format == "xls" ? ExcelReaderFactory.CreateBinaryReader(stream) : ExcelReaderFactory.CreateOpenXmlReader(stream);
        var sheets = new List<(string, List<List<string>>)>();
        do
        {
            var rows = new List<List<string>>();
            while (reader.Read())
            {
                var row = new List<string>();
                for (var i = 0; i < reader.FieldCount; i++) row.Add(Cell(reader.GetValue(i)));
                rows.Add(row);
            }
            // Trim empty trailing rows and columns.
            while (rows.Count > 0 && rows[^1].All(string.IsNullOrEmpty)) rows.RemoveAt(rows.Count - 1);
            var width = rows.Count == 0 ? 0 : rows.Max(r => r.FindLastIndex(v => v.Length > 0) + 1);
            sheets.Add((reader.Name, rows.Select(r => r.Take(width).ToList()).ToList()));
        } while (reader.NextResult());
        if (sheets.All(s => s.Item2.Count == 0)) throw new InvalidDataException("The workbook contains no data.");
        return sheets.Where(s => s.Item2.Count > 0).ToList();
    }

    private static string Cell(object? value) => value switch
    {
        null => "",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        DateTime dt => dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        bool b => b ? "TRUE" : "FALSE",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };

    // MARK: JSON tree conversions

    private static JsonNode YamlToJson(string text)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        if (stream.Documents.Count == 0) throw new InvalidDataException("The YAML document is empty.");
        return YamlNode(stream.Documents[0].RootNode) ?? new JsonObject();
    }

    private static JsonNode? YamlNode(YamlNode node) => node switch
    {
        YamlMappingNode map => new JsonObject(map.Children.Select(kv => KeyValuePair.Create(((YamlScalarNode)kv.Key).Value ?? "", YamlNode(kv.Value)))),
        YamlSequenceNode seq => new JsonArray(seq.Children.Select(YamlNode).ToArray()),
        YamlScalarNode scalar => Scalar(scalar),
        _ => null,
    };

    /// <summary>YAML 1.2 core schema: plain true/false/null/numbers are typed; quoted scalars stay strings.</summary>
    private static JsonNode? Scalar(YamlScalarNode scalar)
    {
        var v = scalar.Value ?? "";
        if (scalar.Style is YamlDotNet.Core.ScalarStyle.Plain)
        {
            if (v is "" or "~" or "null" or "Null" or "NULL") return null;
            if (v is "true" or "True" or "TRUE") return true;
            if (v is "false" or "False" or "FALSE") return false;
            if (long.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l)) return l;
            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && v.Any(char.IsDigit)) return d;
        }
        return v;
    }

    private static string JsonToYaml(JsonNode node)
    {
        var sb = new StringBuilder();
        WriteYaml(sb, node, 0, inSequence: false);
        return sb.ToString();
    }

    private static void WriteYaml(StringBuilder sb, JsonNode? node, int indent, bool inSequence)
    {
        var pad = new string(' ', indent);
        switch (node)
        {
            case JsonObject obj when obj.Count == 0:
                sb.Append("{}\n");
                break;
            case JsonObject obj:
                var first = true;
                foreach (var (key, value) in obj)
                {
                    if (!(first && inSequence)) sb.Append(pad);
                    first = false;
                    sb.Append(YamlKey(key)).Append(':');
                    WriteYamlValue(sb, value, indent);
                }
                break;
            case JsonArray arr when arr.Count == 0:
                sb.Append("[]\n");
                break;
            case JsonArray arr:
                foreach (var item in arr)
                {
                    sb.Append(pad).Append("- ");
                    if (item is JsonObject { Count: > 0 }) WriteYaml(sb, item, indent + 2, inSequence: true);
                    else if (item is JsonArray { Count: > 0 }) { sb.Append('\n'); WriteYaml(sb, item, indent + 2, false); }
                    else sb.Append(YamlScalar(item)).Append('\n');
                }
                break;
            default:
                sb.Append(YamlScalar(node)).Append('\n');
                break;
        }
    }

    private static void WriteYamlValue(StringBuilder sb, JsonNode? value, int indent)
    {
        if (value is JsonObject { Count: > 0 }) { sb.Append('\n'); WriteYaml(sb, value, indent + 2, false); }
        else if (value is JsonArray { Count: > 0 }) { sb.Append('\n'); WriteYaml(sb, value, indent, false); }
        else if (value is JsonObject) sb.Append(" {}\n");
        else if (value is JsonArray) sb.Append(" []\n");
        else sb.Append(' ').Append(YamlScalar(value)).Append('\n');
    }

    private static string YamlKey(string key) => NeedsQuotes(key) ? Quoted(key) : key;

    private static string YamlScalar(JsonNode? node)
    {
        if (node is null) return "null";
        return node.GetValueKind() switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Number => node.ToJsonString(),
            JsonValueKind.String => node.GetValue<string>() is var s && !NeedsQuotes(s) ? s : Quoted(s),
            _ => "null",
        };
    }

    /// <summary>Strings that YAML would read as something else (or that break the syntax) are quoted.</summary>
    private static bool NeedsQuotes(string s) =>
        s.Length == 0 || s.Trim() != s || s.IndexOfAny([':', '#', '\n', '\r', '\t', '"', '\'', '{', '}', '[', ']', ',', '&', '*', '!', '|', '>', '%', '@', '`']) >= 0
        || s.StartsWith('-') || s.StartsWith('?')
        || s is "true" or "false" or "True" or "False" or "TRUE" or "FALSE" or "null" or "Null" or "NULL" or "~" or "yes" or "no" or "on" or "off" or "Yes" or "No"
        || double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private static string Quoted(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t") + "\"";

    private static JsonNode XmlToJson(XDocument doc)
    {
        var root = doc.Root ?? throw new InvalidDataException("The XML document has no root element.");
        return new JsonObject { [root.Name.LocalName] = XmlElement(root) };
    }

    private static JsonNode? XmlElement(XElement e)
    {
        var hasChildren = e.HasElements;
        if (!e.HasAttributes && !hasChildren) return e.Value;
        var obj = new JsonObject();
        foreach (var a in e.Attributes().Where(a => !a.IsNamespaceDeclaration)) obj["@" + a.Name.LocalName] = a.Value;
        foreach (var group in e.Elements().GroupBy(c => c.Name.LocalName))
        {
            var values = group.Select(XmlElement).ToList();
            obj[group.Key] = values.Count == 1 ? values[0] : new JsonArray(values.ToArray());
        }
        var text = string.Concat(e.Nodes().OfType<XText>().Select(t => t.Value)).Trim();
        if (text.Length > 0) obj["#text"] = text;
        return obj;
    }

    private static string JsonToXml(JsonNode node, string rootName)
    {
        XElement Element(string name, JsonNode? value)
        {
            var element = new XElement(XmlName(name));
            switch (value)
            {
                case JsonObject obj:
                    foreach (var (k, v) in obj)
                    {
                        if (k.StartsWith('@') && v is JsonValue) element.SetAttributeValue(XmlName(k[1..]), v.ToString());
                        else if (k == "#text") element.Add(new XText(v?.ToString() ?? ""));
                        else if (v is JsonArray list) foreach (var item in list) element.Add(Element(k, item));
                        else element.Add(Element(k, v));
                    }
                    break;
                case JsonArray arr:
                    foreach (var item in arr) element.Add(Element("item", item));
                    break;
                case null:
                    element.SetAttributeValue(XNamespace.Get("http://www.w3.org/2001/XMLSchema-instance") + "nil", "true");
                    break;
                default:
                    element.Value = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();
                    break;
            }
            return element;
        }
        var root = node is JsonObject { Count: 1 } single && single.First().Value is JsonObject
            ? Element(single.First().Key, single.First().Value)
            : Element(rootName, node);
        return new XDocument(new XDeclaration("1.0", "utf-8", null), root).Declaration + "\n" + root.ToString() + "\n";
    }

    private static string XmlName(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name) sb.Append(char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_');
        var s = sb.Length == 0 ? "item" : sb.ToString();
        return char.IsLetter(s[0]) || s[0] == '_' ? s : "_" + s;
    }

    private static List<List<string>> JsonToRows(JsonNode node)
    {
        var items = node switch
        {
            JsonArray arr => arr,
            JsonObject obj when obj.Count == 1 && obj.First().Value is JsonArray inner => inner,
            _ => throw new InvalidDataException("Only a list of records can become a table."),
        };
        var columns = new List<string>();
        foreach (var item in items.OfType<JsonObject>())
            foreach (var key in item.Select(kv => kv.Key))
                if (!columns.Contains(key)) columns.Add(key);
        if (columns.Count == 0) throw new InvalidDataException("The list contains no records.");
        var rows = new List<List<string>> { columns };
        foreach (var item in items)
        {
            var obj = item as JsonObject ?? throw new InvalidDataException("Every entry must be an object.");
            rows.Add(columns.Select(c => obj[c] switch
            {
                null => "",
                JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
                var other => other.ToJsonString(),
            }).ToList());
        }
        return rows;
    }

    private static JsonNode PlistToJson(XDocument doc)
    {
        var top = doc.Root?.Elements().FirstOrDefault() ?? throw new InvalidDataException("Not an XML property list.");
        return PlistValue(top) ?? new JsonObject();
    }

    private static JsonNode? PlistValue(XElement e) => e.Name.LocalName switch
    {
        "dict" => new JsonObject(e.Elements().Chunk(2).Where(p => p.Length == 2).Select(p => KeyValuePair.Create(p[0].Value, PlistValue(p[1])))),
        "array" => new JsonArray(e.Elements().Select(PlistValue).ToArray()),
        "integer" => long.Parse(e.Value, CultureInfo.InvariantCulture),
        "real" => double.Parse(e.Value, CultureInfo.InvariantCulture),
        "true" => true,
        "false" => false,
        "string" or "date" => e.Value,
        "data" => e.Value.Trim(),
        _ => e.Value,
    };
}
