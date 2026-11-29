using System.Windows.Threading;
using WinFlow.App.Diagnostics;
using WinFlow.App.Interop;

namespace WinFlow.App.Drag;

/// <summary>
/// Turns "left button held + moved + modifier" into a radial menu. Key and
/// cursor state are read only while the left button is down (Raw Input
/// tells us when), at 60 Hz, and the timer stops when it is released.
/// The menu becomes visible only after Explorer's own OLE drag reports real
/// files to WinFlow's drop target; a mouse drag without files (selecting
/// text, moving a window) never shows anything.
/// </summary>
internal sealed class DragCoordinator : IDisposable
{
    private enum Phase { Idle, Pressed, Open }

    private readonly DragWatcher watcher = new();
    private readonly DispatcherTimer timer;
    private readonly RadialController radial;
    private readonly Func<ModifierKey, InteractionMode?> modeFor;
    private Phase phase = Phase.Idle;
    private Native.POINT start;
    private InteractionMode? currentMode;
    private readonly HashSet<ModifierKey> held = [];

    public DragCoordinator(RadialController radial, Func<ModifierKey, InteractionMode?> modeFor)
    {
        this.radial = radial;
        this.modeFor = modeFor;
        timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) => Tick();
        watcher.LeftDown += OnLeftDown;
        watcher.LeftUp += OnLeftUp;
    }

    private void OnLeftDown()
    {
        if (phase != Phase.Idle) return;
        Native.GetCursorPos(out start);
        phase = Phase.Pressed;
        currentMode = null;
        held.Clear();
        timer.Start();
    }

    private void OnLeftUp()
    {
        if (phase == Phase.Idle) return;
        timer.Stop();
        phase = Phase.Idle;
        held.Clear();
        // A drop onto the menu is delivered by OLE around the same time;
        // the radial controller closes itself after handling it.
        radial.DragEnded();
    }

    private void Tick()
    {
        // Safety net: if the button-up message was lost, end the session.
        if (!Native.IsDown(Native.VK_LBUTTON))
        {
            OnLeftUp();
            return;
        }
        UpdateMode();
        Native.GetCursorPos(out var cursor);
        if (phase == Phase.Pressed && currentMode is { } mode && MovedBeyondDragThreshold(cursor))
        {
            phase = Phase.Open;
            TestLog.Write($"probe mode={mode} at={cursor.X},{cursor.Y}");
            radial.Open(cursor, mode);
        }
        else if (phase == Phase.Open && currentMode is { } changed)
        {
            radial.SetMode(changed);
        }
    }

    /// <summary>The most recently pressed configured modifier wins; releasing it keeps the mode.</summary>
    private void UpdateMode()
    {
        foreach (var (key, vk) in new[] { (ModifierKey.Shift, Native.VK_SHIFT), (ModifierKey.Ctrl, Native.VK_CONTROL), (ModifierKey.Alt, Native.VK_MENU) })
        {
            var down = Native.IsDown(vk);
            if (down && held.Add(key) && modeFor(key) is { } mode) currentMode = mode;
            if (!down) held.Remove(key);
        }
    }

    private bool MovedBeyondDragThreshold(Native.POINT p)
    {
        var dx = Math.Abs(p.X - start.X);
        var dy = Math.Abs(p.Y - start.Y);
        return dx >= Native.GetSystemMetrics(Native.SM_CXDRAG) || dy >= Native.GetSystemMetrics(Native.SM_CYDRAG);
    }

    public void Dispose()
    {
        timer.Stop();
        watcher.Dispose();
    }
}
