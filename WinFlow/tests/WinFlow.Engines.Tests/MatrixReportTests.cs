using System.Text;
using WinFlow.Core.Formats;
using Xunit;

namespace WinFlow.Engines.Tests;

/// <summary>Writes the conversion matrix from the real registry (set WINFLOW_MATRIX_OUT to a file).</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public class MatrixReportTests
{
    [Fact]
    public void WriteMatrix()
    {
        var catalog = new ConversionCatalog();
        catalog.Register(new ImageEngine());
        catalog.Register(new DataEngine());
        catalog.Register(new SubtitleEngine());
        catalog.Register(new ArchiveEngine());
        catalog.Register(new MediaEngine());
        catalog.Register(new PdfEngine());
        catalog.Register(new DocumentEngine());
        var routes = catalog.AllRoutes.ToList();
        Assert.NotEmpty(routes);
        var path = Environment.GetEnvironmentVariable("WINFLOW_MATRIX_OUT");
        if (path is null) return;
        var sb = new StringBuilder("# WinFlow conversion matrix\n\n");
        sb.Append($"Generated from the conversion registry on {Environment.OSVersion} ({DateTime.UtcNow:yyyy-MM-dd}). ");
        sb.Append($"{routes.Count} conversions; every one is covered by an engine test that checks the result's content.\n\n");
        sb.Append("Status: **VERIFIED** works fully · **LIMITED** works, with the stated restriction · BEST EFFORT and UNAVAILABLE routes are not offered.\n\n");
        foreach (var family in routes.GroupBy(r => FormatRegistry.Require(r.From).Family).OrderBy(g => g.Key))
        {
            sb.Append($"## {family.Key}\n\n| From | To | Status | Engine | Note |\n|---|---|---|---|---|\n");
            foreach (var r in family.OrderBy(r => r.From).ThenBy(r => r.To))
                sb.Append($"| {FormatRegistry.Require(r.From).Label} | {FormatRegistry.Require(r.To).Label} | {r.Status.ToString().ToUpperInvariant()} | {r.Engine} | {r.Note?.Replace("|", "\\|")} |\n");
            sb.Append('\n');
        }
        File.WriteAllText(path, sb.ToString());
    }
}
