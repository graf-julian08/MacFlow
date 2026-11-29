using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Automation;

namespace WinFlow.E2E;

/// <summary>
/// End-to-end tests with the real Windows Explorer: real files, real OLE
/// drag & drop started by real (SendInput) mouse and keyboard input.
/// Usage: WinFlow.E2E --app path\to\WinFlow.exe --out artifacts-folder
/// </summary>
internal static class Program
{
    private static EventLog log = null!;
    private static string appPath = "";
    private static string outDir = "";
    private static readonly List<(string Name, bool Pass, string Detail)> Results = [];

    [STAThread]
    private static int Main(string[] args)
    {
        Input.SetProcessDpiAwarenessContext(new IntPtr(-4));   // per-monitor v2: physical pixels everywhere
        var app = Arg(args, "--app") ?? throw new ArgumentException("--app missing");
        outDir = Arg(args, "--out") ?? Path.Combine(Path.GetTempPath(), "winflow-e2e-out");
        Directory.CreateDirectory(outDir);
        var root = Path.Combine(Path.GetTempPath(), "WinFlow E2E Ü " + DateTime.Now.ToString("HHmmss"));
        Directory.CreateDirectory(root);
        log = new EventLog(Path.Combine(outDir, "events.log"));

        appPath = app;
        var psi = new ProcessStartInfo(app) { UseShellExecute = false, ArgumentList = { "--background" } };
        psi.Environment["WINFLOW_TEST_LOG"] = log.Path;
        using var process = Process.Start(psi)!;
        try
        {
            if (log.WaitFor("ready", 20000) is null) throw new TimeoutException("WinFlow did not start.");
            Run("convert_png_to_jpg", () => ConvertSingle(root));
            Run("drop_on_center_cancels", () => DropAndExpectNoChange(root, "center", "drop-cancel"));
            Run("drop_outside_does_nothing", () => DropAndExpectNoChange(root, "outside", "drop-outside"));
            Run("escape_cancels_drag", () => DropAndExpectNoChange(root, "escape", "drag-ended-without-drop"));
            Run("drag_without_modifier_shows_nothing", () => NoModifier(root));
            Run("mode_switch_and_copy_path", () => ModeSwitchCopyPath(root));
            Run("two_files_to_bmp", () => TwoFiles(root));
            Run("more_page_to_ico", () => MorePage(root));
            Run("action_shortcut", () => ActionShortcut(root));
            Run("action_copy_to", () => ActionTransfer(root, move: false));
            Run("action_move_to", () => ActionTransfer(root, move: true));
            Run("action_float_and_drag_out", () => ActionFloat(root));
            Run("action_terminal", () => ActionTerminal(root));
            Run("tool_crop", () => ToolCrop(root));
            Run("tool_rotate", () => ToolRotate(root));
            Run("tool_enhance", () => ToolEnhance(root));
            Run("tool_metadata", () => ToolMetadata(root));
            Run("tool_compress", () => ToolCompress(root));
            Run("tool_volume_options_panel", () => ToolVolume(root));
            Run("tool_ocr_windows", () => ToolOcr(root));
            Run("settings_remap_modifiers", () => SettingsRemap(root));
            Run("autostart_and_settings_file", AutostartAndSettings);
            Run("process_alive_and_explorer_responsive", () =>
            {
                Check(!process.HasExited, "WinFlow exited");
                var folder = NewFolder(root, "final");
                Files.WritePng(Path.Combine(folder, "probe.png"), 40, 40);
                Check(Explorer.Responsive(folder, "probe.png"), "Explorer did not respond");
                return "WinFlow running, Explorer responsive";
            });
        }
        catch (Exception e)
        {
            Results.Add(("harness", false, e.ToString()));
        }
        finally
        {
            ReleaseAll();
            if (!process.HasExited) process.Kill();
        }

        var report = new StringBuilder("WinFlow end-to-end tests (real Windows Explorer)\n\n");
        foreach (var (name, pass, detail) in Results) report.AppendLine($"{(pass ? "PASS" : "FAIL")}  {name}  {detail}");
        report.AppendLine().AppendLine("Event log:").AppendLine(string.Join('\n', log.Lines()));
        File.WriteAllText(Path.Combine(outDir, "e2e-report.txt"), report.ToString());
        Console.WriteLine(report);
        return Results.All(r => r.Pass) && Results.Count > 0 ? 0 : 1;
    }

    // MARK: Scenarios

    private static string ConvertSingle(string root)
    {
        var folder = NewFolder(root, "convert");
        var source = Path.Combine(folder, "Grüße Foto 1.png");
        Files.WritePng(source, 320, 200);
        var hash = Files.Hash(source);
        var window = Explorer.Open(folder);
        try
        {
            var visible = StartDrag(Explorer.Item(window, "Grüße Foto 1.png"), Input.VK_SHIFT);
            Check(visible.Contains("mode=Convert"), "convert menu expected: " + visible);
            Check(Items(visible).Contains("JPG"), "JPG missing: " + visible);
            Check(!Items(visible).Contains("PNG"), "own format must not be offered: " + visible);
            MoveToItem(visible, "JPG");
            Shot("convert-hover");
            log.Mark();
            Input.LeftUp();
            Input.KeyUp(Input.VK_SHIFT);
            var result = log.WaitFor("result", 15000) ?? throw new Exception("no result logged");
            Check(result.Contains("success=True"), result);
            var jpg = Path.Combine(folder, "Grüße Foto 1.jpg");
            Check(File.Exists(jpg), "result file missing");
            var (format, w, h) = Files.Image(jpg);
            Check(format == "jpg" && w == 320 && h == 200, $"wrong content: {format} {w}x{h}");
            Check(File.Exists(source) && Files.Hash(source) == hash, "original changed or moved");
            Check(Directory.GetFiles(folder).Length == 2, "unexpected files: " + string.Join(", ", Directory.GetFiles(folder).Select(Path.GetFileName)));
            Shot("convert-done");
            return $"JPEG {w}x{h} written, original unchanged";
        }
        finally { Explorer.Close(window); }
    }

    private static string DropAndExpectNoChange(string root, string how, string expectedEvent)
    {
        var folder = NewFolder(root, how);
        var source = Path.Combine(folder, "keep.png");
        Files.WritePng(source, 100, 80);
        var hash = Files.Hash(source);
        var window = Explorer.Open(folder);
        try
        {
            var visible = StartDrag(Explorer.Item(window, "keep.png"), Input.VK_SHIFT);
            var (cx, cy, _) = Geometry(visible);
            log.Mark();
            switch (how)
            {
                case "center":
                    Input.Glide(cx, cy);
                    Thread.Sleep(300);
                    Input.LeftUp();
                    break;
                case "outside":
                    // Far from the wheel but still over the Explorer window: Explorer
                    // would move the file here (Shift) if WinFlow did not catch it.
                    var rect = window.Current.BoundingRectangle;
                    var tx = cx > rect.Left + rect.Width / 2 ? (int)rect.Left + 40 : (int)rect.Right - 40;
                    Input.Glide(tx, (int)rect.Bottom - 40, 16);
                    Thread.Sleep(300);
                    Shot("outside-before-release");
                    Input.LeftUp();
                    break;
                default:
                    Input.KeyDown(Input.VK_ESCAPE);
                    Input.KeyUp(Input.VK_ESCAPE);
                    Thread.Sleep(300);
                    Input.LeftUp();
                    break;
            }
            Input.KeyUp(Input.VK_SHIFT);
            // With "None" as the last effect, OLE ends the drag with DragLeave
            // instead of Drop; WinFlow then logs drag-ended-without-drop.
            var ev = log.WaitFor(expectedEvent, 4000) ?? log.WaitFor("drag-ended-without-drop", 1000);
            Thread.Sleep(800);
            Check(ev is not null, $"expected '{expectedEvent}', got: {string.Join(" / ", log.New())}");
            Check(!log.New().Any(l => l.Contains("result")), "an action ran");
            Check(File.Exists(source) && Files.Hash(source) == hash, "original changed or moved");
            Check(Directory.GetFiles(folder).Length == 1, "unexpected files: " + string.Join(", ", Directory.GetFiles(folder).Select(Path.GetFileName)));
            return $"'{EventLog.Event(ev!)}', no action, folder and original unchanged";
        }
        finally { ReleaseAll(); Explorer.Close(window); }
    }

    private static string NoModifier(string root)
    {
        var folder = NewFolder(root, "plain");
        var source = Path.Combine(folder, "plain.png");
        Files.WritePng(source, 50, 50);
        var window = Explorer.Open(folder);
        try
        {
            var p = Explorer.Center(Explorer.Item(window, "plain.png"));
            log.Mark();
            Input.Glide((int)p.X, (int)p.Y);
            Thread.Sleep(200);
            Input.LeftDown();
            Input.Glide((int)p.X + 60, (int)p.Y + 90, 14);
            Thread.Sleep(400);
            Input.LeftUp();
            Thread.Sleep(800);
            Check(!log.New().Any(l => l.Contains("probe") || l.Contains("radial-visible")), "menu opened without modifier");
            Check(File.Exists(source), "file vanished");
            return "no menu, Explorer behaved normally";
        }
        finally { ReleaseAll(); Explorer.Close(window); }
    }

    private static string ModeSwitchCopyPath(string root)
    {
        var folder = NewFolder(root, "modes");
        var source = Path.Combine(folder, "path test.png");
        Files.WritePng(source, 60, 60);
        var window = Explorer.Open(folder);
        try
        {
            var visible = StartDrag(Explorer.Item(window, "path test.png"), Input.VK_SHIFT);
            Check(visible.Contains("mode=Convert"), visible);
            log.Mark();
            Input.KeyDown(Input.VK_MENU);                 // Alt → Actions
            Input.Glide(Input2.Cursor().X + 4, Input2.Cursor().Y + 3, 3);
            var actions = log.WaitFor("radial-visible mode=Actions", 3000) ?? throw new Exception("no switch to Actions: " + string.Join(" / ", log.New()));
            Check(Items(actions).Contains("Copy Path"), actions);
            MoveToItem(actions, "Copy Path");
            Shot("actions-hover");
            log.Mark();
            Input.LeftUp();
            Input.KeyUp(Input.VK_MENU);
            Input.KeyUp(Input.VK_SHIFT);
            var result = log.WaitFor("result", 8000) ?? throw new Exception("no result");
            Check(result.Contains("success=True"), result);
            var text = System.Windows.Clipboard.GetText();
            Check(text == source, $"clipboard: '{text}'");
            // Alt released alone may focus a menu bar: dismiss it.
            Input.KeyDown(Input.VK_ESCAPE);
            Input.KeyUp(Input.VK_ESCAPE);
            return "Convert → Actions switch, path on the clipboard";
        }
        finally { ReleaseAll(); Explorer.Close(window); }
    }

    private static string TwoFiles(string root)
    {
        var folder = NewFolder(root, "two");
        var a = Path.Combine(folder, "a one.png");
        var b = Path.Combine(folder, "b two.png");
        Files.WritePng(a, 64, 48);
        Files.WritePng(b, 48, 64);
        var window = Explorer.Open(folder);
        try
        {
            var itemA = Explorer.Item(window, "a one.png");
            var itemB = Explorer.Item(window, "b two.png");
            ((SelectionItemPattern)itemA.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            ((SelectionItemPattern)itemB.GetCurrentPattern(SelectionItemPattern.Pattern)).AddToSelection();
            Thread.Sleep(400);
            var visible = StartDrag(itemB, Input.VK_SHIFT);
            Check(EventLog.Field(visible, "files") == "2", "expected 2 files: " + visible);
            MoveToItem(visible, "BMP");
            log.Mark();
            Input.LeftUp();
            Input.KeyUp(Input.VK_SHIFT);
            var result = log.WaitFor("result", 15000) ?? throw new Exception("no result");
            Check(result.Contains("success=True"), result);
            var outA = Files.Image(Path.Combine(folder, "a one.bmp"));
            var outB = Files.Image(Path.Combine(folder, "b two.bmp"));
            Check(outA == ("bmp", 64, 48) && outB == ("bmp", 48, 64), $"wrong outputs {outA} {outB}");
            return "two BMP files with the right sizes";
        }
        finally { ReleaseAll(); Explorer.Close(window); }
    }

    private static string MorePage(string root)
    {
        var folder = NewFolder(root, "more");
        var source = Path.Combine(folder, "icon source.png");
        Files.WritePng(source, 128, 96);
        var window = Explorer.Open(folder);
        try
        {
            var visible = StartDrag(Explorer.Item(window, "icon source.png"), Input.VK_SHIFT);
            Check(Items(visible).Contains("MORE"), "no MORE segment: " + visible);
            Check(!Items(visible).Contains("ICO"), "ICO should be on page 2: " + visible);
            log.Mark();
            MoveToItem(visible, "MORE");
            var page2 = log.WaitFor("radial-visible", 3000) ?? throw new Exception("page did not flip: " + string.Join(" / ", log.New()));
            Check(page2.Contains("page=1") && Items(page2).Contains("BACK") && Items(page2).Contains("ICO"), page2);
            Thread.Sleep(900);   // resting on BACK must not flip back (pager lock)
            Check(!log.New().Skip(1).Any(l => l.Contains("radial-visible")), "pager flipped back: " + string.Join(" / ", log.New()));
            Shot("more-page");
            MoveToItem(page2, "ICO");
            log.Mark();
            Input.LeftUp();
            Input.KeyUp(Input.VK_SHIFT);
            var result = log.WaitFor("result", 15000) ?? throw new Exception("no result");
            Check(result.Contains("success=True"), result);
            Thread.Sleep(500);
            Shot("toast");
            var (format, w, h) = Files.Image(Path.Combine(folder, "icon source.ico"));
            Check(format == "ico" && w > 0 && w <= 256, $"wrong icon {format} {w}x{h}");
            return $"MORE → page 2 (locked), ICO {w}x{h} written";
        }
        finally { ReleaseAll(); Explorer.Close(window); }
    }

    // MARK: Actions (Alt)

    /// <summary>Alt-drag the file onto an action and release.</summary>
    private static void RunAction(AutomationElement item, string action, bool opensDialog = false)
    {
        var visible = StartDrag(item, Input.VK_MENU);
        Check(visible.Contains("mode=Actions"), "actions menu expected: " + visible);
        MoveToItem(visible, action);
        log.Mark();
        Input.LeftUp();
        Input.KeyUp(Input.VK_MENU);
        Thread.Sleep(150);
        if (opensDialog) return;             // Esc would cancel the dialog that opens now
        Input.KeyDown(Input.VK_ESCAPE);      // a lone Alt release may focus a menu bar
        Input.KeyUp(Input.VK_ESCAPE);
    }

    private static string ActionShortcut(string root)
    {
        var folder = NewFolder(root, "shortcut");
        var source = Path.Combine(folder, "Ziel Datei.png");
        Files.WritePng(source, 40, 40);
        var window = Explorer.Open(folder);
        try
        {
            RunAction(Explorer.Item(window, "Ziel Datei.png"), "Shortcut");
            var result = log.WaitFor("result", 8000) ?? throw new Exception("no result");
            Check(result.Contains("success=True"), result);
            var lnk = Path.Combine(folder, "Ziel Datei.png - Shortcut.lnk");
            Check(File.Exists(lnk), "shortcut missing");
            var target = Files.ShortcutTarget(lnk);
            Check(string.Equals(target, source, StringComparison.OrdinalIgnoreCase), $"shortcut points to '{target}'");
            return "real .lnk pointing to the file";
        }
        finally { ReleaseAll(); Explorer.Close(window); }
    }

    private static string ActionTransfer(string root, bool move)
    {
        var folder = NewFolder(root, move ? "move-src" : "copy-src");
        var target = NewFolder(root, move ? "move-dst" : "copy-dst");
        var source = Path.Combine(folder, "Datei Ü.png");
        Files.WritePng(source, 64, 32);
        var hash = Files.Hash(source);
        File.WriteAllText(Path.Combine(target, "Datei Ü.png"), "existing");      // must not be overwritten
        var window = Explorer.Open(folder);
        try
        {
            RunAction(Explorer.Item(window, "Datei Ü.png"), move ? "Move to…" : "Copy to…", opensDialog: true);
            var dialog = Dialogs.WaitForFolderDialog(move ? "Move to" : "Copy to");
            Shot((move ? "move" : "copy") + "-dialog");
            Dialogs.ChooseFolder(dialog, target);
            var result = log.WaitFor("result", 10000) ?? throw new Exception("no result");
            Check(result.Contains("success=True"), result);
            var copied = Path.Combine(target, "Datei Ü (2).png");
            Check(File.Exists(copied) && Files.Hash(copied) == hash, "transferred file missing or different");
            Check(File.ReadAllText(Path.Combine(target, "Datei Ü.png")) == "existing", "existing file was overwritten");
            Check(File.Exists(source) != move, move ? "original still there after move" : "original gone after copy");
            return move ? "moved, verified, original removed, nothing overwritten" : "copied, verified, original kept, nothing overwritten";
        }
        finally { ReleaseAll(); Explorer.Close(window); }
    }

    private static string ActionFloat(string root)
    {
        var folder = NewFolder(root, "float-src");
        var target = NewFolder(root, "float-dst");
        var source = Path.Combine(folder, "schwebend.png");
        Files.WritePng(source, 50, 50);
        var hash = Files.Hash(source);
        var window = Explorer.Open(folder);
        try
        {
            RunAction(Explorer.Item(window, "schwebend.png"), "Float");
            Check(log.WaitFor("shelf items=1", 6000) is not null, "shelf did not take the file: " + string.Join(" / ", log.New()));
            Thread.Sleep(600);
            Shot("shelf");
            Explorer.Close(window);
            var dst = Explorer.Open(target);
            var shelf = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, "WinFlow Shelf"))
                        ?? throw new Exception("shelf window not found");
            var row = shelf.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "schwebend.png"))
                      ?? throw new Exception("shelf row not found");
            var from = row.Current.BoundingRectangle;
            var to = dst.Current.BoundingRectangle;
            log.Mark();
            Input.Glide((int)(from.Left + from.Width / 2), (int)(from.Top + from.Height / 2), 8);
            Thread.Sleep(200);
            Input.LeftDown();
            Input.Glide((int)(from.Left + from.Width / 2) - 20, (int)(from.Top + from.Height / 2) - 10, 5, 30);
            Input.Glide((int)(to.Left + to.Width / 2), (int)(to.Top + to.Height / 2), 20, 25);
            Thread.Sleep(400);
            Input.LeftUp();
            var done = log.WaitFor("shelf drag-done", 6000) ?? throw new Exception("drag from the shelf did not finish: " + string.Join(" / ", log.New()));
            var copied = Path.Combine(target, "schwebend.png");
            for (var i = 0; i < 40 && !File.Exists(copied); i++) Thread.Sleep(100);
            Check(File.Exists(copied) && Files.Hash(copied) == hash, "Explorer did not receive the file: " + done);
            Check(File.Exists(source) && Files.Hash(source) == hash, "original moved or changed");
            Explorer.Close(dst);
            return "shelf holds the file; dragged into Explorer as a copy, original kept";
        }
        finally { ReleaseAll(); Explorer.Close(window); }
    }

    private static string ActionTerminal(string root)
    {
        var folder = NewFolder(root, "terminal");
        var source = Path.Combine(folder, "t.png");
        Files.WritePng(source, 20, 20);
        var before = Process.GetProcesses().Where(p => p.ProcessName is "powershell" or "WindowsTerminal" or "OpenConsole").Select(p => p.Id).ToHashSet();
        var window = Explorer.Open(folder);
        try
        {
            RunAction(Explorer.Item(window, "t.png"), "Terminal");
            var result = log.WaitFor("result", 8000) ?? throw new Exception("no result");
            Check(result.Contains("success=True"), result);
            Thread.Sleep(1500);
            var started = Process.GetProcesses().Where(p => p.ProcessName is "powershell" or "WindowsTerminal" or "OpenConsole" && !before.Contains(p.Id)).ToList();
            Check(started.Count > 0, "no terminal process started");
            Shot("terminal");
            foreach (var p in started) { try { p.Kill(true); } catch (Exception) { } }
            return $"{EventLog.Field(result, "title")}… started ({started[0].ProcessName})";
        }
        finally { ReleaseAll(); Explorer.Close(window); }
    }

    // MARK: Tools (Ctrl) with popups

    /// <summary>Ctrl-drag onto a tool; returns the panel window that opens.</summary>
    private static AutomationElement OpenTool(string folder, string file, string tool, string panelTitle)
    {
        var window = Explorer.Open(folder);
        try
        {
            var visible = StartDrag(Explorer.Item(window, file), Input.VK_CONTROL);
            Check(visible.Contains("mode=Tools"), "tools menu expected: " + visible);
            if (!Items(visible).Contains(tool))
            {
                log.Mark();
                MoveToItem(visible, "MORE");
                visible = log.WaitFor("radial-visible", 3000) ?? throw new Exception("no second page");
            }
            MoveToItem(visible, tool);
            log.Mark();
            Input.LeftUp();
            Input.KeyUp(Input.VK_CONTROL);
            Check(log.WaitFor("panel-open", 5000) is not null, "panel did not open: " + string.Join(" / ", log.New()));
        }
        finally { ReleaseAll(); Explorer.Close(window); }
        var panel = Dialogs.WaitForWindowStartingWith(panelTitle);
        Thread.Sleep(900);
        return panel;
    }

    private static void SetValue(AutomationElement panel, string id, string value) =>
        ((ValuePattern)Dialogs.ById(panel, id).GetCurrentPattern(ValuePattern.Pattern)).SetValue(value);

    private static void SetRange(AutomationElement panel, string id, double value) =>
        ((RangeValuePattern)Dialogs.ById(panel, id).GetCurrentPattern(RangeValuePattern.Pattern)).SetValue(value);

    private static void Click(AutomationElement panel, string id) =>
        ((InvokePattern)Dialogs.ById(panel, id).GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    private static string FinishTool(AutomationElement panel, string name)
    {
        Shot("panel-" + name);
        log.Mark();
        Click(panel, "primary");
        var done = log.WaitFor("tool-", 20000) ?? throw new Exception("tool did not finish");
        Check(done.Contains("tool-done"), done);
        Thread.Sleep(400);
        Shot("panel-" + name + "-done");
        return EventLog.Field(done, "outputs");
    }

    private static string ToolCrop(string root)
    {
        var folder = NewFolder(root, "crop");
        Files.WritePng(Path.Combine(folder, "zuschneiden.png"), 400, 300);
        var panel = OpenTool(folder, "zuschneiden.png", "Crop", "Crop");
        SetValue(panel, "crop.x", "50");
        SetValue(panel, "crop.y", "40");
        SetValue(panel, "crop.width", "200");
        SetValue(panel, "crop.height", "120");
        var output = FinishTool(panel, "crop");
        var (format, w, h) = Files.Image(output);
        Check(format == "png" && w == 200 && h == 120, $"crop result {format} {w}x{h}");
        return "200×120 crop written";
    }

    private static string ToolRotate(string root)
    {
        var folder = NewFolder(root, "rotate");
        Files.WritePng(Path.Combine(folder, "drehen.png"), 300, 120);
        var panel = OpenTool(folder, "drehen.png", "Rotate", "Rotate");
        Click(panel, "rotate.right");
        Thread.Sleep(300);
        var output = FinishTool(panel, "rotate");
        var (_, w, h) = Files.Image(output);
        Check((w, h) == (120, 300), $"rotated size {w}x{h}");
        return "rotated 90° (300×120 → 120×300)";
    }

    private static string ToolEnhance(string root)
    {
        var folder = NewFolder(root, "enhance");
        var source = Path.Combine(folder, "hell.png");
        Files.WritePng(source, 200, 150);
        var panel = OpenTool(folder, "hell.png", "Edit", "Enhance");
        SetRange(panel, "enhance.brightness", 60);
        Thread.Sleep(500);
        var output = FinishTool(panel, "enhance");
        Check(Files.MeanBrightness(output) > Files.MeanBrightness(source) + 5, "not brighter");
        return "brightness +60 applied (measured)";
    }

    private static string ToolMetadata(string root)
    {
        var folder = NewFolder(root, "metadata");
        var source = Path.Combine(folder, "foto mit exif.jpg");
        Files.WriteJpegWithAuthor(source, 160, 120, "Alter Autor");
        var panel = OpenTool(folder, "foto mit exif.jpg", "Metadata", "Metadata");
        SetValue(panel, "metadata.Artist", "E2E Autorin");
        var output = FinishTool(panel, "metadata");
        var author = Files.JpegAuthor(output);
        Check(author == "E2E Autorin", $"author '{author}'");
        Check(Files.JpegAuthor(source) == "Alter Autor", "original changed");
        return "author written (read back via WIC), original unchanged";
    }

    private static string ToolCompress(string root)
    {
        var folder = NewFolder(root, "compress");
        var source = Path.Combine(folder, "gross.jpg");
        Files.WriteNoiseJpeg(source, 900, 700);
        var panel = OpenTool(folder, "gross.jpg", "Compress", "Compress");
        SetRange(panel, "compress.quality", 35);
        Thread.Sleep(900);
        var output = FinishTool(panel, "compress");
        var before = new FileInfo(source).Length;
        var after = new FileInfo(output).Length;
        Check(after < before, $"not smaller: {before} → {after}");
        return $"{before / 1024} KB → {after / 1024} KB";
    }

    private static string ToolVolume(string root)
    {
        var folder = NewFolder(root, "volume");
        var source = Path.Combine(folder, "leise.wav");
        Files.WriteSineWav(source, seconds: 2, amplitude: 0.1);
        var panel = OpenTool(folder, "leise.wav", "Volume", "Volume");
        SetRange(panel, "audio.volume", 6);
        var output = FinishTool(panel, "volume");
        var before = Files.WavPeak(source);
        var after = Files.WavPeak(output);
        Check(after > before * 1.8 && after < before * 2.2, $"peak {before:0.000} → {after:0.000}");
        return $"+6 dB measured (peak {before:0.000} → {after:0.000})";
    }

    private static string ToolOcr(string root)
    {
        var folder = NewFolder(root, "ocr");
        Files.WriteTextImage(Path.Combine(folder, "scan.png"), "WinFlow Recognition 2026");
        var window = Explorer.Open(folder);
        try
        {
            var visible = StartDrag(Explorer.Item(window, "scan.png"), Input.VK_CONTROL);
            if (!Items(visible).Contains("Recognize Text"))
            {
                log.Mark();
                MoveToItem(visible, "MORE");
                visible = log.WaitFor("radial-visible", 3000) ?? throw new Exception("no second page");
            }
            MoveToItem(visible, "Recognize Text");
            log.Mark();
            Input.LeftUp();
            Input.KeyUp(Input.VK_CONTROL);
            var result = log.WaitFor("result", 20000) ?? throw new Exception("no result");
            Check(result.Contains("success=True"), result);
            var text = File.ReadAllText(EventLog.Field(result, "outputs"));
            Check(text.Contains("Recognition", StringComparison.OrdinalIgnoreCase) && text.Contains("2026"), $"recognised: '{text.Trim()}'");
            return $"Windows OCR recognised \"{text.Trim()}\"";
        }
        finally { ReleaseAll(); Explorer.Close(window); }
    }

    // MARK: Settings

    private static void Choose(AutomationElement window, string comboId, string value)
    {
        var combo = Dialogs.ById(window, comboId);
        ((ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        Thread.Sleep(300);
        var item = combo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, value))
                   ?? AutomationElement.RootElement.FindFirst(TreeScope.Descendants, new AndCondition(
                       new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem), new PropertyCondition(AutomationElement.NameProperty, value)))
                   ?? throw new Exception($"'{value}' not in {comboId}");
        ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        try { ((ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse(); } catch (InvalidOperationException) { }
        Thread.Sleep(200);
    }

    private static AutomationElement OpenSettings()
    {
        Process.Start(new ProcessStartInfo(appPath) { UseShellExecute = false });   // second start → settings of the running WinFlow
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 10000)
        {
            var w = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, "WinFlow Settings"));
            if (w is not null) { Thread.Sleep(500); return w; }
            Thread.Sleep(200);
        }
        throw new TimeoutException("Settings did not open on the second start.");
    }

    private static void SelectPage(AutomationElement settings, string page) =>
        ((SelectionItemPattern)Dialogs.ById(settings, "settings.nav." + page).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();

    private static string SettingsRemap(string root)
    {
        var settings = OpenSettings();
        SelectPage(settings, "shortcuts");
        Thread.Sleep(400);
        Shot("settings-shortcuts");
        Choose(settings, "settings.key.convert", "Alt");
        Choose(settings, "settings.key.actions", "Shift");
        log.Mark();
        Click(settings, "settings.save");
        Check(log.WaitFor("settings-saved", 4000) is not null, "settings not saved");
        ((WindowPattern)settings.GetCurrentPattern(WindowPattern.Pattern)).Close();
        var folder = NewFolder(root, "remap");
        Files.WritePng(Path.Combine(folder, "remap.png"), 60, 60);
        var window = Explorer.Open(folder);
        string mode;
        try
        {
            var visible = StartDrag(Explorer.Item(window, "remap.png"), Input.VK_MENU);
            mode = EventLog.Field(visible, "mode");
            Input.KeyDown(Input.VK_ESCAPE);
            Input.KeyUp(Input.VK_ESCAPE);
        }
        finally { ReleaseAll(); Explorer.Close(window); }
        // Back to the defaults, through the UI.
        settings = OpenSettings();
        Click(settings, "settings.reset");
        log.Mark();
        Click(settings, "settings.save");
        Check(log.WaitFor("settings-saved", 4000) is not null, "defaults not saved");
        ((WindowPattern)settings.GetCurrentPattern(WindowPattern.Pattern)).Close();
        Check(mode == "Convert", $"Alt opened {mode} instead of Convert");
        return "Alt remapped to Convert and back to the defaults";
    }

    private static string AutostartAndSettings()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        var value = key?.GetValue("WinFlow") as string ?? throw new Exception("no autostart entry");
        Check(value.Contains("WinFlow.exe", StringComparison.OrdinalIgnoreCase) && value.Contains("--background"), value);
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinFlow", "settings.json");
        Check(File.Exists(file), "settings.json missing");
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        Check(json.RootElement.GetProperty("ConvertModifier").GetString() == "Shift", "defaults not restored");
        return "per-user autostart entry and valid settings file";
    }

    // MARK: Drag helpers

    /// <summary>Presses on the item, starts Explorer's drag, holds the modifier; returns the radial-visible event.</summary>
    private static string StartDrag(AutomationElement item, ushort modifier)
    {
        var p = Explorer.Center(item);
        log.Mark();
        Input.Glide((int)p.X, (int)p.Y, 8);
        Thread.Sleep(250);
        Input.LeftDown();
        Thread.Sleep(150);
        Input.Glide((int)p.X + 14, (int)p.Y + 10, 6, 30);   // Explorer starts its OLE drag
        Input.KeyDown(modifier);
        Thread.Sleep(150);
        Input.Glide((int)p.X + 70, (int)p.Y + 50, 12, 25);
        Input.Glide((int)p.X + 78, (int)p.Y + 56, 4, 40);   // moves over WinFlow's drop target
        var visible = log.WaitFor("radial-visible", 6000);
        if (visible is null)
        {
            Shot("no-radial");
            throw new Exception("radial menu did not appear; log: " + string.Join(" / ", log.New()));
        }
        Thread.Sleep(350);   // opening animation
        Shot("radial-open");
        return visible;
    }

    private static (int X, int Y, double Scale) Geometry(string visible)
    {
        var center = EventLog.Field(visible, "center").Split(',');
        return (int.Parse(center[0]), int.Parse(center[1]), double.Parse(EventLog.Field(visible, "scale"), System.Globalization.CultureInfo.InvariantCulture));
    }

    private static List<string> Items(string visible) => EventLog.Field(visible, "items").Split('|').ToList();

    private static void MoveToItem(string visible, string label)
    {
        var items = Items(visible);
        var index = items.IndexOf(label);
        Check(index >= 0, $"'{label}' not in {string.Join(",", items)}");
        var (cx, cy, scale) = Geometry(visible);
        var outer = double.Parse(EventLog.Field(visible, "outer"), System.Globalization.CultureInfo.InvariantCulture);
        var inner = double.Parse(EventLog.Field(visible, "inner"), System.Globalization.CultureInfo.InvariantCulture);
        var angle = index * 2 * Math.PI / items.Count;
        var r = (inner + outer) / 2 * scale;
        Input.Glide((int)Math.Round(cx + r * Math.Sin(angle)), (int)Math.Round(cy - r * Math.Cos(angle)), 14, 25);
        Thread.Sleep(350);
    }

    // MARK: Utilities

    private static void Run(string name, Func<string> scenario)
    {
        try
        {
            Results.Add((name, true, scenario()));
        }
        catch (Exception e)
        {
            Shot("fail-" + name);
            Results.Add((name, false, e.Message));
        }
        finally
        {
            ReleaseAll();
            Thread.Sleep(600);
        }
    }

    private static void ReleaseAll()
    {
        foreach (var vk in new[] { Input.VK_SHIFT, Input.VK_CONTROL, Input.VK_MENU }) Input.KeyUp(vk);
        Input.LeftUp();
    }

    private static string NewFolder(string root, string name)
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static int shot;
    private static void Shot(string name)
    {
        try { Files.Screenshot(Path.Combine(outDir, $"{++shot:00}-{name}.png")); } catch (Exception) { }
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

internal static class Input2
{
    public static Input.POINT Cursor() { Input.GetCursorPos(out var p); return p; }
}
