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
        _ => ToolItems(files),
    };

    /// <summary>Image formats the tools can open.</summary>
    private static readonly HashSet<string> EditableImages = ["jpg", "png", "webp", "tiff", "avif", "bmp", "gif", "jp2", "jxl", "heic", "psd", "tga", "ico", "svg", "exr"];

    private static List<RadialItem> ToolItems(IReadOnlyList<ClassifiedFile> files)
    {
        if (files.Count == 0) return [];
        var items = new List<RadialItem>();
        if (files.All(f => f.Format is { } fmt && EditableImages.Contains(fmt.Id)))
        {
            if (files.Count == 1)
            {
                items.Add(Panel("tool.compress", "Compress", "\uE7B8", f => new UI.Tools.CompressPanel(f[0])));
                items.Add(Panel("tool.metadata", "Metadata", "\uE946", f => new UI.Tools.MetadataPanel(f[0])));
                items.Add(Panel("tool.enhance", "Edit", "\uE790", f => new UI.Tools.EnhancePanel(f[0])));
                items.Add(Panel("tool.crop", "Crop", "\uE7A8", f => new UI.Tools.CropPanel(f[0])));
                items.Add(Panel("tool.rotate", "Rotate", "\uE7AD", f => new UI.Tools.RotatePanel(f[0])));
            }
            items.Add(new RadialItem("tool.clean", "Clean Metadata", "\uE74D", SupportStatus.Verified, async (list, ct) =>
            {
                var outputs = new List<string>();
                foreach (var f in list) outputs.Add(await Engines.Tools.ImageTools.WriteMetadataAsync(f, new Dictionary<string, string>(), false, true, ct));
                return ActionResult.Ok(list.Count == 1 ? "Metadata removed" : $"Metadata removed from {list.Count} pictures",
                                       outputs.Count == 1 ? Path.GetFileName(outputs[0]) : $"{outputs.Count} new files", [.. outputs]);
            }));
            if (files.Count == 1)
            {
                items.Add(Panel("tool.background", "Background", "\uE771", f => new UI.Tools.BackgroundPanel(f[0])));
                items.Add(Panel("tool.resize", "Resize", "\uE740", f => new UI.Tools.ResizePanel(f[0])));
            }
            items.Add(new RadialItem("tool.makePdf", "Make PDF", "\uE8A5", SupportStatus.Verified, async (list, ct) =>
            {
                var pdf = await Engines.Tools.ImageTools.MakePdfAsync(list, ct);
                return ActionResult.Ok(list.Count == 1 ? "PDF created" : $"PDF with {list.Count} pages created", Path.GetFileName(pdf), pdf);
            }));
        }
        return items;
    }

    /// <summary>A tool with a popup: opening the panel is the action; the panel reports the result.</summary>
    private static RadialItem Panel(string id, string label, string glyph, Func<IReadOnlyList<ClassifiedFile>, Window> create) =>
        new(id, label, glyph, SupportStatus.Verified, (list, _) =>
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                var panel = create(list);
                panel.Show();
                panel.Activate();
                Diagnostics.TestLog.Write($"panel-open id={id}");
            });
            return Task.FromResult(new ActionResult(true, "", null, []) { Cancelled = true });
        });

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
        static string Count(IReadOnlyList<ClassifiedFile> l) => l.Count == 1 ? Path.GetFileName(l[0].Path.TrimEnd(Path.DirectorySeparatorChar)) : $"{l.Count} items";
        return
        [
            new RadialItem("action.share", "Share", "\uE72D", SupportStatus.Verified, async (list, _) =>
            {
                await Application.Current.Dispatcher.InvokeAsync(() => Actions.ShareUI.ShowAsync(UI.ShareHost.Handle, list.Select(f => f.Path).ToList())).Task.Unwrap();
                return ActionResult.Ok("Share", Count(list));
            }),
            new RadialItem("action.float", "Float", "\uE718", SupportStatus.Verified, (list, _) =>
            {
                Application.Current.Dispatcher.Invoke(() => UI.ShelfWindow.Shared.Add(list.Select(f => f.Path)));
                return Task.FromResult(ActionResult.Ok("Added to the shelf", Count(list)));
            }),
            new RadialItem("action.copyTo", "Copy to…", "\uE8C8", SupportStatus.Verified, (list, ct) => TransferAsync(list, move: false, ct)),
            new RadialItem("action.moveTo", "Move to…", "\uE8DE", SupportStatus.Verified, (list, ct) => TransferAsync(list, move: true, ct)),
            new RadialItem("action.copyPath", "Copy Path", "\uE71B", SupportStatus.Verified, (list, _) =>
            {
                var text = string.Join(Environment.NewLine, list.Select(f => f.Path));
                Application.Current.Dispatcher.Invoke(() => Clipboard.SetText(text));
                return Task.FromResult(ActionResult.Ok(list.Count == 1 ? "Path copied" : $"{list.Count} paths copied", text));
            }),
            new RadialItem("action.reveal", "Explorer", "\uEC50", SupportStatus.Verified, (list, _) =>
            {
                Actions.Shell.Reveal(list.Select(f => f.Path).ToList());
                return Task.FromResult(ActionResult.Ok("Shown in Explorer", Count(list)));
            }),
            new RadialItem("action.terminal", "Terminal", "\uE756", SupportStatus.Verified, (list, _) =>
            {
                var first = list[0].Path;
                var folder = Directory.Exists(first) ? first : Path.GetDirectoryName(first)!;
                var app = Actions.Shell.OpenTerminal(folder);
                return Task.FromResult(ActionResult.Ok($"Opened {app}", folder));
            }),
            new RadialItem("action.shortcut", "Shortcut", "\uE71B", SupportStatus.Verified, (list, _) =>
            {
                var links = list.Select(f => Actions.Shell.CreateShortcut(f.Path)).ToArray();
                return Task.FromResult(ActionResult.Ok(links.Length == 1 ? "Shortcut created" : $"{links.Length} shortcuts created",
                                                       Path.GetFileName(links[0]), links));
            }),
        ];
    }

    /// <summary>Copy to… / Move to…: asks for the folder, then a safe transfer (never overwrites).</summary>
    private static async Task<ActionResult> TransferAsync(IReadOnlyList<ClassifiedFile> list, bool move, CancellationToken ct)
    {
        var folder = await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = move ? "Move to" : "Copy to",
                InitialDirectory = LastFolder ?? Path.GetDirectoryName(list[0].Path) ?? "",
            };
            return dialog.ShowDialog() == true ? dialog.FolderName : null;
        });
        if (folder is null) return new ActionResult(true, "", null, []) { Cancelled = true };
        LastFolder = folder;
        var done = await FileTransfer.TransferAsync(list.Select(f => f.Path).ToList(), folder, move, cancellation: ct);
        var verb = move ? "Moved" : "Copied";
        return ActionResult.Ok(done.Count == 1 ? $"{verb} to {Path.GetFileName(folder)}" : $"{verb} {done.Count} items to {Path.GetFileName(folder)}",
                               done.Count == 1 ? Path.GetFileName(done[0].Destination) : folder, [.. done.Select(d => d.Destination)]);
    }

    private static string? LastFolder;
}
