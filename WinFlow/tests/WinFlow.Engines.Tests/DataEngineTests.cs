using System.Text.Json.Nodes;
using System.Xml.Linq;
using ClosedXML.Excel;
using WinFlow.Core.Files;
using Xunit;

namespace WinFlow.Engines.Tests;

public class DataEngineTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("wf-data-").FullName;
    private static readonly DataEngine Engine = new();
    public void Dispose() => Directory.Delete(dir, recursive: true);

    private const string Json = """
        { "name": "Grüße – 写真", "count": 3, "price": 9.5, "active": true, "nothing": null,
          "tags": ["a", "b: c", "true"], "nested": { "deep": { "x": 1 } },
          "items": [ { "id": 1, "label": "eins" }, { "id": 2, "label": "zwei, drei" } ] }
        """;

    private const string Csv = "Name,Ort,Menge\r\n\"Müller, Anna\",Zürich,12\r\n\"Zitat \"\"x\"\"\",\"Zeile1\nZeile2\",0\r\nÖzil,Köln,-3.5\r\n";

    private string Write(string name, string content)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private async Task<string> Convert(string path, string to)
    {
        var file = FileClassifier.Classify(path);
        var route = Engine.Routes.Single(r => r.From == file.Format!.Id && r.To == to);
        var result = await Engine.ConvertAsync(file, route, ConversionOptions.Default, null, default);
        Assert.Empty(Directory.GetFiles(dir, SafeOutput.TempPrefix + "*"));
        return Assert.Single(result.Files);
    }

    [Fact]
    public async Task JsonYamlRoundTripKeepsValuesAndTypes()
    {
        var yaml = await Convert(Write("data.json", Json), "yaml");
        var back = await Convert(yaml, "json");
        var original = JsonNode.Parse(Json)!;
        var roundTrip = JsonNode.Parse(File.ReadAllText(back))!;
        Assert.True(JsonNode.DeepEquals(original, roundTrip), File.ReadAllText(yaml));
    }

    [Fact]
    public async Task JsonToXmlAndBack()
    {
        var xml = await Convert(Write("data.json", Json), "xml");
        var doc = XDocument.Load(xml);
        Assert.Equal("Grüße – 写真", doc.Root!.Element("name")!.Value);
        Assert.Equal(3, doc.Root.Elements("tags").Count());
        Assert.Equal("1", doc.Root.Element("nested")!.Element("deep")!.Element("x")!.Value);
        var json = JsonNode.Parse(File.ReadAllText(await Convert(xml, "json")))!;
        Assert.Equal("zwei, drei", json["data"]!["items"]![1]!["label"]!.GetValue<string>());
    }

    [Fact]
    public async Task XmlAttributesAndTextBecomeKeys()
    {
        var xml = Write("catalog.xml", """<?xml version="1.0"?><catalog lang="de"><book id="1">Faust</book><book id="2">Räuber</book></catalog>""");
        var json = JsonNode.Parse(File.ReadAllText(await Convert(xml, "json")))!;
        Assert.Equal("de", json["catalog"]!["@lang"]!.GetValue<string>());
        Assert.Equal("Räuber", json["catalog"]!["book"]![1]!["#text"]!.GetValue<string>());
        var yaml = File.ReadAllText(await Convert(xml, "yaml"));
        Assert.Contains("\"@lang\": de", yaml);
    }

    [Fact]
    public async Task JsonRecordsToCsv()
    {
        var csv = await Convert(Write("list.json", """[{"a":1,"b":"x, y"},{"a":2,"c":{"n":1}}]"""), "csv");
        var rows = DataEngine.ParseDelimited(File.ReadAllText(csv), ',');
        Assert.Equal(["a", "b", "c"], rows[0]);
        Assert.Equal(["1", "x, y", ""], rows[1]);
        Assert.Equal(["2", "", "{\"n\":1}"], rows[2]);
    }

    [Fact]
    public async Task JsonThatIsNotATableIsRefused()
    {
        await Assert.ThrowsAnyAsync<InvalidDataException>(() => Convert(Write("x.json", """{"a":1}"""), "csv"));
        Assert.Single(Directory.GetFiles(dir));
    }

    [Theory]
    [InlineData("tsv")] [InlineData("json")] [InlineData("html")] [InlineData("xlsx")]
    public async Task CsvKeepsQuotesCommasNewlinesAndUmlauts(string to)
    {
        var output = await Convert(Write("table.csv", Csv), to);
        List<List<string>> rows = to switch
        {
            "tsv" => DataEngine.ParseDelimited(File.ReadAllText(output), '\t'),
            "json" => [["Name", "Ort", "Menge"], .. JsonNode.Parse(File.ReadAllText(output))!.AsArray()
                          .Select(o => new List<string> { o!["Name"]!.GetValue<string>(), o["Ort"]!.GetValue<string>(), o["Menge"]!.GetValue<string>() })],
            "xlsx" => ReadXlsx(output),
            _ => [],
        };
        if (to == "html")
        {
            var html = File.ReadAllText(output);
            Assert.Contains("<th>Name</th>", html);
            Assert.Contains("<td>Müller, Anna</td>", html);
            Assert.Contains("Zitat &quot;x&quot;", html);
            Assert.Contains("Zürich", html);
            return;
        }
        Assert.Equal(4, rows.Count);
        Assert.Equal("Müller, Anna", rows[1][0]);
        Assert.Equal("Zitat \"x\"", rows[2][0]);
        Assert.Equal("Zeile1\nZeile2", rows[2][1]);
        Assert.Equal("-3.5", rows[3][2]);
    }

    private static List<List<string>> ReadXlsx(string path)
    {
        using var stream = File.OpenRead(path);
        using var wb = new XLWorkbook(stream);
        var ws = wb.Worksheet(1);
        return ws.RangeUsed()!.Rows().Select(r => r.Cells().Select(c => c.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList()).ToList();
    }

    [Fact]
    public async Task TsvToCsv()
    {
        var csv = await Convert(Write("t.tsv", "a\tb\n1\t\"x, y\"\n"), "csv");
        Assert.Equal("a,b\r\n1,\"x, y\"\r\n", File.ReadAllText(csv).TrimStart('﻿'));
    }

    [Fact]
    public async Task WorkbookWithTwoSheetsBecomesAFolderOfCsvFiles()
    {
        var path = Path.Combine(dir, "book.xlsx");
        using (var wb = new XLWorkbook())
        {
            var s1 = wb.Worksheets.Add("Umsatz");
            s1.Cell(1, 1).Value = "Artikel"; s1.Cell(1, 2).Value = "Menge"; s1.Cell(1, 3).Value = "Summe";
            s1.Cell(2, 1).Value = "Äpfel"; s1.Cell(2, 2).Value = 12; s1.Cell(2, 3).FormulaA1 = "B2*2";
            s1.Cell(3, 1).Value = "Datum"; s1.Cell(3, 2).Value = new DateTime(2026, 11, 28);
            var s2 = wb.Worksheets.Add("Notes");
            s2.Cell(1, 1).Value = "Größe";
            // Like Excel, store the computed formula results in the file.
            wb.SaveAs(path, new ClosedXML.Excel.SaveOptions { EvaluateFormulasBeforeSaving = true });
        }
        var folder = await Convert(path, "csv");
        Assert.True(Directory.Exists(folder));
        Assert.EndsWith("book (CSV)", folder);
        var files = Directory.GetFiles(folder).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(["Notes.csv", "Umsatz.csv"], files);
        var rows = DataEngine.ParseDelimited(File.ReadAllText(Path.Combine(folder, "Umsatz.csv")), ',');
        Assert.Equal(["Äpfel", "12", "24"], rows[1]);        // formula → its value
        Assert.Equal("2026-11-28", rows[2][1]);
        var json = JsonNode.Parse(File.ReadAllText(await Convert(path, "json")))!;
        Assert.Equal("Äpfel", json["Umsatz"]![0]!["Artikel"]!.GetValue<string>());
        Assert.Contains("<h2>Notes</h2>", File.ReadAllText(await Convert(path, "html")));
    }

    [Fact]
    public async Task XmlPlistToJson()
    {
        var plist = Write("settings.plist", """
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0"><dict><key>Name</key><string>Grüße</string><key>Count</key><integer>4</integer>
            <key>On</key><true/><key>List</key><array><real>1.5</real></array></dict></plist>
            """);
        var json = JsonNode.Parse(File.ReadAllText(await Convert(plist, "json")))!;
        Assert.Equal("Grüße", json["Name"]!.GetValue<string>());
        Assert.Equal(4, json["Count"]!.GetValue<long>());
        Assert.True(json["On"]!.GetValue<bool>());
        Assert.Equal(1.5, json["List"]![0]!.GetValue<double>());
    }

    [Fact]
    public async Task BrokenInputsFailWithoutFiles()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => Convert(Write("bad.json", "{ \"a\": "), "yaml"));
        await Assert.ThrowsAnyAsync<Exception>(() => Convert(Write("bad.xml", "<a><b></a>"), "json"));
        await Assert.ThrowsAnyAsync<Exception>(() => Convert(Write("empty.csv", ""), "json"));
        Assert.Equal(3, Directory.GetFiles(dir).Length);
    }

    [Fact]
    public async Task Windows1252CsvIsReadCorrectly()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var path = Path.Combine(dir, "ansi.csv");
        File.WriteAllBytes(path, System.Text.Encoding.GetEncoding(1252).GetBytes("Name\r\nMüller\r\n"));
        var json = JsonNode.Parse(File.ReadAllText(await Convert(path, "json")))!;
        Assert.Equal("Müller", json[0]!["Name"]!.GetValue<string>());
    }
}
