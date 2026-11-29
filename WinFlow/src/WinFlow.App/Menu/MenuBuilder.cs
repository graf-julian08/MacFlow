using System.IO;
using System.Windows;
using WinFlow.App.Drag;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;
using WinFlow.App.UI.Tools;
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
        catalog.Register(new DocumentEngine());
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
            if (files.Count == 1)
            {
                items.Add(Direct("tool.ocr", "Recognize Text", "\uE8D2", async (f, ct) => [await Actions.OcrTool.RecognizeAsync(f[0], ct)], "Text recognised — please check it"));
                items.Add(new RadialItem("tool.readQr", "Read QR", "\uED14", SupportStatus.Verified, async (list, ct) =>
                {
                    var codes = await Task.Run(() => Engines.Tools.CodeReader.Read(list[0].Path), ct);
                    if (codes.Count == 0) return ActionResult.Fail("No QR code or barcode found", Path.GetFileName(list[0].Path));
                    var text = string.Join(Environment.NewLine, codes.Select(c => c.Text));
                    Application.Current.Dispatcher.Invoke(() => Clipboard.SetText(text));
                    return ActionResult.Ok(codes.Count == 1 ? $"{codes[0].Format} copied" : $"{codes.Count} codes copied", text);
                }));
            }
            items.Add(new RadialItem("tool.makePdf", "Make PDF", "\uE8A5", SupportStatus.Verified, async (list, ct) =>
            {
                var pdf = await Engines.Tools.ImageTools.MakePdfAsync(list, ct);
                return ActionResult.Ok(list.Count == 1 ? "PDF created" : $"PDF with {list.Count} pages created", Path.GetFileName(pdf), pdf);
            }));
        }
        var ids = files.Select(f => f.Format?.Id).ToHashSet();
        var family = files.Select(f => f.Family).Distinct().ToList();
        if (family is [FileFamily.Video] && files.Count == 1) items.AddRange(VideoTools());
        if (family is [FileFamily.Audio] && files.Count == 1) items.AddRange(AudioTools());
        if (family is [FileFamily.Pdf]) items.AddRange(PdfTools(files.Count));
        if (family is [FileFamily.Archive] && files.All(f => f.Format?.Id is "zip" or "7z" or "tar" or "tgz" or "tbz2" or "txz")) items.AddRange(ArchiveTools());
        if (ids.All(i => i is "json" or "xml")) items.AddRange(DataTools());
        if (files.Count == 1 && ids.All(i => i is "srt" or "vtt" or "sbv")) items.Add(Options("tool.shift", "Shift Timing", "\uE916", "Shift", "Subtitles shifted",
            "Positive values make subtitles appear later, negative earlier.",
            [new NumberField("shift.ms", "Shift by", 0, "ms")],
            async (f, v, ct) => [await Engines.Tools.SubtitleTools.ShiftAsync(f[0], TimeSpan.FromMilliseconds(v.Number("shift.ms")), ct)]));
        return items;
    }

    private static string Seconds(double s) => s.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";

    private static List<RadialItem> VideoTools() =>
    [
        Options("tool.videoCompress", "Compress", "\uE7B8", "Compress", "Video compressed", "H.264 with a quality-based setting; the original is not changed.",
            [new SliderField("video.quality", "Quality", 18, 35, 26, 1, q => q switch { <= 21 => "High", <= 27 => "Balanced", _ => "Small" }),
             new ChoiceField("video.height", "Maximum height", ["Original", "1080 p", "720 p", "480 p"])],
            async (f, v, ct) => [await Engines.Tools.MediaTools.CompressVideoAsync(f[0], (int)v.Number("video.quality"),
                v.Choice("video.height") switch { 1 => 1080, 2 => 720, 3 => 480, _ => null }, null, ct)]),
        Trim("tool.trim"),
        Options("tool.videoRotate", "Rotate", "\uE7AD", "Rotate", "Video rotated", "The picture is turned; sound is kept as it is.",
            [new ChoiceField("video.rotate", "Rotation", ["90° right", "180°", "90° left"])],
            async (f, v, ct) => [await Engines.Tools.MediaTools.RotateVideoAsync(f[0], v.Choice("video.rotate") switch { 0 => 90, 1 => 180, _ => 270 }, null, ct)]),
        Direct("tool.mute", "Mute", "\uE74F", async (f, ct) => [await Engines.Tools.MediaTools.MuteAsync(f[0], ct)], "Sound removed"),
        Direct("tool.extractAudio", "Extract Audio", "\uE8D6", async (f, ct) => (await Catalog.ConvertAsync(f[0], "m4a", cancellation: ct)).Files, "Audio extracted"),
        Options("tool.snapshot", "Snapshot", "\uE722", "Save Frame", "Frame saved", "Saves the frame at that moment as a PNG picture.",
            [new NumberField("video.time", "Time", 0, "seconds")],
            async (f, v, ct) => [await Engines.Tools.MediaTools.SnapshotAsync(f[0], v.Number("video.time"), ct)]),
        Options("tool.speed", "Speed", "\uEC4A", "Change Speed", "Speed changed", "Sound keeps its pitch.",
            [new ChoiceField("video.speed", "Speed", ["0.5×", "0.75×", "1.25×", "1.5×", "2×", "4×"], 4)],
            async (f, v, ct) => [await Engines.Tools.MediaTools.SpeedAsync(f[0], new[] { 0.5, 0.75, 1.25, 1.5, 2, 4 }[v.Choice("video.speed")], null, ct)]),
        Options("tool.videoResize", "Resize", "\uE740", "Resize", "Video resized", "The width follows the aspect ratio.",
            [new ChoiceField("video.resize", "Height", ["1080 p", "720 p", "480 p", "360 p"], 1)],
            async (f, v, ct) => [await Engines.Tools.MediaTools.ResizeVideoAsync(f[0], new[] { 1080, 720, 480, 360 }[v.Choice("video.resize")], null, ct)]),
    ];

    private static RadialItem Trim(string id) => Options(id, "Trim", "\uE78A", "Trim", "Trimmed", "Cuts are frame-accurate; the original is not changed.",
        [new NumberField("trim.start", "Start", 0, "seconds"), new NumberField("trim.end", "End", 10, "seconds")],
        async (f, v, ct) => [await Engines.Tools.MediaTools.TrimAsync(f[0], v.Number("trim.start"), v.Number("trim.end"), null, ct)]);

    private static List<RadialItem> AudioTools() =>
    [
        Trim("tool.audioTrim"),
        Options("tool.volume", "Volume", "\uE767", "Apply", "Volume changed", "Positive values are louder. Very high values can distort.",
            [new SliderField("audio.volume", "Change", -20, 20, 6, 1, d => (d > 0 ? "+" : "") + d.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " dB")],
            async (f, v, ct) => [await Engines.Tools.MediaTools.VolumeAsync(f[0], v.Number("audio.volume"), null, ct)]),
        Direct("tool.normalize", "Normalize", "\uE9D9", async (f, ct) => [await Engines.Tools.MediaTools.NormalizeAsync(f[0], null, ct)], "Loudness normalised"),
        Options("tool.fade", "Fade", "\uE9E9", "Apply", "Fades added", "Fade-in at the start, fade-out at the end.",
            [new NumberField("fade.in", "Fade in", 2, "seconds"), new NumberField("fade.out", "Fade out", 2, "seconds")],
            async (f, v, ct) => [await Engines.Tools.MediaTools.FadeAsync(f[0], v.Number("fade.in"), v.Number("fade.out"), null, ct)]),
        Options("tool.silence", "Remove Silence", "\uE74F", "Remove", "Silence removed", "Pauses quieter than −50 dB are shortened to this length.",
            [new NumberField("silence.min", "Keep pauses up to", 0.5, "seconds")],
            async (f, v, ct) => [await Engines.Tools.MediaTools.RemoveSilenceAsync(f[0], v.Number("silence.min"), null, ct)]),
        Options("tool.channels", "Channels", "\uE8D6", "Apply", "Channels changed", "Mono mixes both channels together.",
            [new ChoiceField("audio.channels", "Channels", ["Mono", "Stereo"])],
            async (f, v, ct) => [await Engines.Tools.MediaTools.ChannelsAsync(f[0], v.Choice("audio.channels") == 0 ? 1 : 2, null, ct)]),
        Options("tool.audioCompress", "Compress", "\uE7B8", "Compress", "Audio compressed", "MP3 stays MP3; other formats become AAC (M4A).",
            [new ChoiceField("audio.bitrate", "Bit rate", ["64 kbit/s", "96 kbit/s", "128 kbit/s", "192 kbit/s"], 2)],
            async (f, v, ct) => [await Engines.Tools.MediaTools.CompressAudioAsync(f[0], new[] { 64, 96, 128, 192 }[v.Choice("audio.bitrate")], null, ct)]),
    ];

    private static List<RadialItem> PdfTools(int count)
    {
        var list = new List<RadialItem>();
        if (!Engines.Tools.PdfTools.Available) return list;
        if (count > 1)
        {
            list.Add(Direct("tool.merge", "Merge", "\uE71D", async (f, ct) => [await Engines.Tools.PdfTools.MergeAsync(f, ct)], "PDFs merged"));
            return list;
        }
        var font = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "segoeui.ttf");
        list.Add(Direct("tool.pdfCompress", "Compress", "\uE7B8", async (f, ct) => [await Engines.Tools.PdfTools.CompressAsync(f[0], ct)], "PDF optimised"));
        list.Add(Direct("tool.split", "Split", "\uE8C6", async (f, ct) => [await Engines.Tools.PdfTools.SplitAsync(f[0], ct)], "PDF split"));
        list.Add(Options("tool.pages", "Pages", "\uE8A9", "Extract", "Pages extracted", "Examples: 1-3,5 or 2-z (z = last page).",
            [new TextField("pages.range", "Pages", "1-z")], async (f, v, ct) => [await Engines.Tools.PdfTools.ExtractPagesAsync(f[0], v.Text("pages.range").Trim(), ct)]));
        list.Add(Options("tool.rotatePages", "Rotate Pages", "\uE7AD", "Rotate", "Pages rotated", "Example: 1-z for all pages.",
            [new ChoiceField("pages.angle", "Rotation", ["90° right", "180°", "90° left"]), new TextField("pages.which", "Pages", "1-z")],
            async (f, v, ct) => [await Engines.Tools.PdfTools.RotatePagesAsync(f[0], v.Choice("pages.angle") switch { 0 => 90, 1 => 180, _ => -90 }, v.Text("pages.which").Trim(), ct)]));
        list.Add(Direct("tool.ocr", "OCR", "\uE8D2", async (f, ct) => [await Actions.OcrTool.RecognizeAsync(f[0], ct)], "Text recognised — please check it"));
        list.Add(Direct("tool.extractText", "Extract Text", "\uE8D2", async (f, ct) => (await Catalog.ConvertAsync(f[0], "txt", cancellation: ct)).Files, "Text extracted"));
        list.Add(Direct("tool.extractImages", "Extract Images", "\uEB9F", async (f, ct) => [await Engines.Tools.PdfTools.ExtractImagesAsync(f[0], ct)], "Pictures extracted"));
        list.Add(Options("tool.watermark", "Watermark", "\uE790", "Add", "Watermark added", "Light grey text across every page.",
            [new TextField("watermark.text", "Text", "CONFIDENTIAL")], async (f, v, ct) => [await Engines.Tools.PdfTools.WatermarkAsync(f[0], v.Text("watermark.text"), font, ct)]));
        list.Add(Direct("tool.pageNumbers", "Page Numbers", "\uE8EF", async (f, ct) => [await Engines.Tools.PdfTools.PageNumbersAsync(f[0], font, ct)], "Page numbers added"));
        list.Add(Options("tool.protect", "Protect", "\uE72E", "Protect", "Password added", "AES-256. Without this password the PDF cannot be opened.",
            [new TextField("protect.password", "Password", Secret: true), new TextField("protect.repeat", "Repeat", Secret: true)],
            async (f, v, ct) =>
            {
                if (v.Text("protect.password") != v.Text("protect.repeat")) throw new ArgumentException("The two passwords differ.");
                return [await Engines.Tools.PdfTools.ProtectAsync(f[0], v.Text("protect.password"), ct)];
            }));
        list.Add(Options("tool.unlock", "Unlock", "\uE785", "Unlock", "Password removed", "Creates a copy that opens without a password.",
            [new TextField("unlock.password", "Current password", Secret: true)],
            async (f, v, ct) => [await Engines.Tools.PdfTools.UnlockAsync(f[0], v.Text("unlock.password"), ct)]));
        return list;
    }

    private static List<RadialItem> ArchiveTools() =>
    [
        Direct("tool.extract", "Extract", "\uE8B7", async (f, ct) =>
        {
            var outputs = new List<string>();
            foreach (var file in f) outputs.Add(await Engines.Tools.ArchiveTools.ExtractAsync(file, ct));
            return outputs;
        }, "Extracted"),
        new RadialItem("tool.testArchive", "Test", "\uE9D5", SupportStatus.Verified, async (list, ct) =>
        {
            var (files, bytes) = await Engines.Tools.ArchiveTools.TestAsync(list[0], ct);
            return ActionResult.Ok("Archive is intact", $"{files} files, {bytes / 1024.0 / 1024.0:0.##} MB — every entry was read completely.");
        }),
    ];

    private static List<RadialItem> DataTools() =>
    [
        Direct("tool.pretty", "Pretty Print", "\uE8E9", async (f, ct) =>
        {
            var outputs = new List<string>();
            foreach (var file in f) outputs.Add(await Engines.Tools.DataTools.ReformatAsync(file, true, ct));
            return outputs;
        }, "Formatted"),
        Direct("tool.minify", "Minify", "\uE8E8", async (f, ct) =>
        {
            var outputs = new List<string>();
            foreach (var file in f) outputs.Add(await Engines.Tools.DataTools.ReformatAsync(file, false, ct));
            return outputs;
        }, "Minified"),
    ];

    /// <summary>A tool that runs at once and reports in the status notice.</summary>
    private static RadialItem Direct(string id, string label, string glyph, Func<IReadOnlyList<ClassifiedFile>, CancellationToken, Task<IReadOnlyList<string>>> run, string done) =>
        new(id, label, glyph, SupportStatus.Verified, async (list, ct) =>
        {
            var outputs = await run(list, ct);
            return ActionResult.Ok(done, outputs.Count == 1 ? Path.GetFileName(outputs[0]) : $"{outputs.Count} new files", [.. outputs]);
        });

    /// <summary>A tool with an options popup.</summary>
    private static RadialItem Options(string id, string label, string glyph, string primary, string done, string note, Field[] fields,
                                      Func<IReadOnlyList<ClassifiedFile>, FieldValues, CancellationToken, Task<IReadOnlyList<string>>> run) =>
        Panel(id, label, glyph, f => OptionsPanel.Create(label, glyph, f, primary, done, note, fields, run));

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
                var settings = AppState.Settings;
                var options = new ConversionOptions
                {
                    OutputDirectory = settings.OutputFolder, JpegQuality = settings.JpegQuality,
                    WebpQuality = settings.WebpQuality, AvifQuality = settings.AvifQuality,
                };
                foreach (var file in list) outputs.AddRange((await Catalog.ConvertAsync(file, route.To, options, cancellation: ct)).Files);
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
