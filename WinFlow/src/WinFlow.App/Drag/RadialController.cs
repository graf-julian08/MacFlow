using System.IO;
using System.Windows;
using System.Windows.Threading;
using WinFlow.App.Diagnostics;
using WinFlow.App.Interop;
using WinFlow.App.Menu;
using WinFlow.App.UI;
using WinFlow.Core.Files;

namespace WinFlow.App.Drag;

/// <summary>
/// One radial-menu session: probe → (files reported by OLE) → visible menu
/// → drop on a segment runs the action, anything else does nothing.
/// </summary>
internal sealed class RadialController
{
    private readonly RadialWindow window = new();
    private readonly List<CatchWindow> catchers = [];
    private IReadOnlyList<ClassifiedFile> files = [];
    private InteractionMode mode;
    private bool open;
    private bool dropHandled;

    public event Action<RadialItem, IReadOnlyList<ClassifiedFile>>? ItemChosen;

    public RadialController()
    {
        window.FilesEntered += OnFilesEntered;
        window.Dropped += OnDropped;
        // Create the window once up front so opening is instant.
        _ = window.Handle;
    }

    public void Open(Native.POINT cursor, InteractionMode newMode)
    {
        mode = newMode;
        files = [];
        dropHandled = false;
        open = true;
        window.Conceal(animated: false);
        window.ShowItems([], "", "");
        window.PlaceAt(cursor);
        window.Show();
    }

    public void SetMode(InteractionMode newMode)
    {
        if (!open || newMode == mode) return;
        mode = newMode;
        if (files.Count > 0) Populate();
    }

    private void OnFilesEntered(string[] paths)
    {
        if (!open || files.Count > 0) return;
        files = FileClassifier.ClassifyAll(paths.Where(p => File.Exists(p) || Directory.Exists(p)).Take(500));
        if (files.Count == 0) return;
        ShowCatchers();
        Populate();
        window.Reveal();
    }

    private void Populate()
    {
        var items = MenuBuilder.Build(mode, files);
        var detail = files.Count == 1 ? Path.GetFileName(files[0].Path) : $"{files.Count} items";
        window.ShowItems(items, mode.Title(), detail);
        var (cx, cy) = CenterOnScreen();
        TestLog.Write($"radial-visible mode={mode} center={cx},{cy} scale={Native.ScaleAt(new Native.POINT { X = cx, Y = cy }):0.###} " +
                      $"outer={window.Layout.OuterRadius} inner={window.Layout.InnerRadius} count={items.Count} files={files.Count} " +
                      $"items={string.Join('|', items.Select(i => i.Label))}");
    }

    private (int X, int Y) CenterOnScreen()
    {
        var p = window.PointToScreen(new Point(RadialWindow.Size / 2, RadialWindow.Size / 2));
        return ((int)Math.Round(p.X), (int)Math.Round(p.Y));
    }

    private void ShowCatchers()
    {
        var monitors = Native.Monitors();
        while (catchers.Count < monitors.Count)
        {
            var c = new CatchWindow();
            c.DroppedOutside += () => { TestLog.Write("drop-outside"); dropHandled = true; Close(); };
            catchers.Add(c);
        }
        for (var i = 0; i < catchers.Count; i++)
        {
            if (i < monitors.Count)
            {
                catchers[i].Cover(monitors[i].Bounds);
                catchers[i].Show();
            }
            else
            {
                catchers[i].Hide();
            }
        }
        // The wheel stays above the catch surfaces.
        Native.SetWindowPos(window.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private void OnDropped(int index)
    {
        if (!open) return;
        dropHandled = true;
        var items = window.Items;
        if (index >= 0 && index < items.Count && files.Count > 0)
        {
            var item = items[index];
            TestLog.Write($"drop segment={item.Label} files={files.Count}");
            var chosen = files;
            Close();
            ItemChosen?.Invoke(item, chosen);
        }
        else
        {
            TestLog.Write("drop-cancel");
            Close();
        }
    }

    /// <summary>The left button went up; close unless a drop is about to arrive.</summary>
    public void DragEnded()
    {
        if (!open) return;
        // OLE may deliver Drop slightly after the button-up notification.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (open && !dropHandled) TestLog.Write("drag-ended-without-drop");
            Close();
        };
        timer.Start();
    }

    private void Close()
    {
        if (!open) return;
        open = false;
        foreach (var c in catchers) c.Hide();
        window.Conceal(animated: true, () => { if (!open) window.Hide(); });
        files = [];
    }
}
