using System.IO;
using System.Windows;
using WinFlow.App.Drag;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;
using WinFlow.Engines;

namespace WinFlow.App.Menu;

/// <summary>Builds the radial menu for the dropped files and the active mode.</summary>
internal static class MenuBuilder
{
    /// <summary>All conversion engines; the first registered for a pair wins.</summary>
    public static readonly ConversionCatalog Catalog = CreateCatalog();

    private static ConversionCatalog CreateCatalog()
    {
        var catalog = new ConversionCatalog();
        catalog.Register(new ImageEngine());
        catalog.Register(new DataEngine());
        catalog.Register(new SubtitleEngine());
        catalog.Register(new ArchiveEngine());
        catalog.Register(new MediaEngine());
        catalog.Register(new PdfEngine());
        return catalog;
    }

    /// <summary>Target order in the menu (most used first), as in MacFlow.</summary>
    private static readonly string[] Preferred =
        ["jpg", "png", "webp", "pdf", "heic", "tiff", "avif", "bmp", "gif", "jp2", "jxl", "ico",
         "mp4", "mov", "mkv", "webm", "gif", "mp3", "m4a", "wav", "flac", "ogg", "opus",
         "docx", "txt", "md", "html", "rtf", "odt", "csv", "tsv", "xlsx", "json", "yaml", "xml",
         "srt", "vtt", "zip", "7z", "tgz", "txz", "tbz2", "tar"];

    public static IReadOnlyList<RadialItem> Build(InteractionMode mode, IReadOnlyList<ClassifiedFile> files) => mode switch
    {
        InteractionMode.Convert => ConvertItems(files),
        InteractionMode.Actions => ActionItems(files),
        _ => [],
    };

    private static List<RadialItem> ConvertItems(IReadOnlyList<ClassifiedFile> files)
    {
        var routes = Catalog.TargetsFor(files)
            .OrderBy(r => Array.IndexOf(Preferred, r.To) is var i && i >= 0 ? i : int.MaxValue)
            .ThenBy(r => r.To);
        return routes.Select(route => new RadialItem("convert." + route.To, FormatRegistry.Require(route.To).Label, Glyph(route.To), route.Status,
            async (list, ct) =>
            {
                var outputs = new List<string>();
                foreach (var file in list) outputs.AddRange((await Catalog.ConvertAsync(file, route.To, cancellation: ct)).Files);
                var label = FormatRegistry.Require(route.To).Label;
                return ActionResult.Ok(list.Count == 1 ? $"Converted to {label}" : $"Converted {list.Count} files to {label}",
                                       outputs.Count == 1 ? Path.GetFileName(outputs[0]) : $"{outputs.Count} new files", [.. outputs]);
            }, Note: route.Note)).ToList();
    }

    private static string Glyph(string format) => FormatRegistry.Require(format).Family switch
    {
        FileFamily.Image => "",
        FileFamily.Pdf or FileFamily.Document => "",
        FileFamily.Video => "",
        FileFamily.Audio => "",
        FileFamily.Archive => "",
        FileFamily.Spreadsheet => "",
        _ => "",
    };

    private static List<RadialItem> ActionItems(IReadOnlyList<ClassifiedFile> files)
    {
        if (files.Count == 0) return [];
        return
        [
            new RadialItem("action.copyPath", "Copy Path", "", SupportStatus.Verified, (list, _) =>
            {
                var text = string.Join(Environment.NewLine, list.Select(f => f.Path));
                Application.Current.Dispatcher.Invoke(() => Clipboard.SetText(text));
                return Task.FromResult(ActionResult.Ok(list.Count == 1 ? "Path copied" : $"{list.Count} paths copied", text));
            }),
        ];
    }
}
