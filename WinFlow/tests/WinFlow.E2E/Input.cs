using System.Runtime.InteropServices;

namespace WinFlow.E2E;

/// <summary>Real input through SendInput — the same path as a physical mouse and keyboard.</summary>
internal static class Input
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public INPUTUNION u; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    private const uint MOUSEEVENTF_MOVE = 0x0001, MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004,
                       MOUSEEVENTF_ABSOLUTE = 0x8000, MOUSEEVENTF_VIRTUALDESK = 0x4000, KEYEVENTF_KEYUP = 0x0002;
    public const ushort VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_ESCAPE = 0x1B;

    private static void Send(INPUT input)
    {
        if (SendInput(1, [input], Marshal.SizeOf<INPUT>()) != 1) throw new InvalidOperationException($"SendInput failed ({Marshal.GetLastWin32Error()})");
    }

    private static void Mouse(uint flags, int x = 0, int y = 0)
    {
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        var nx = (int)Math.Round((x - vx) * 65535.0 / (vw - 1));
        var ny = (int)Math.Round((y - vy) * 65535.0 / (vh - 1));
        Send(new INPUT { type = 0, u = new INPUTUNION { mi = new MOUSEINPUT { dx = nx, dy = ny, dwFlags = flags | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK } } });
    }

    public static void MoveTo(int x, int y) => Mouse(MOUSEEVENTF_MOVE, x, y);

    /// <summary>Moves in small steps with pauses, like a hand, so drag loops see every position.</summary>
    public static void Glide(int x, int y, int steps = 12, int pauseMs = 25)
    {
        GetCursorPos(out var from);
        for (var i = 1; i <= steps; i++)
        {
            MoveTo(from.X + (x - from.X) * i / steps, from.Y + (y - from.Y) * i / steps);
            Thread.Sleep(pauseMs);
        }
    }

    public static void LeftDown() { GetCursorPos(out var p); Mouse(MOUSEEVENTF_LEFTDOWN | MOUSEEVENTF_MOVE, p.X, p.Y); }
    public static void LeftUp() { GetCursorPos(out var p); Mouse(MOUSEEVENTF_LEFTUP | MOUSEEVENTF_MOVE, p.X, p.Y); }

    public static void KeyDown(ushort vk) => Send(new INPUT { type = 1, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKey(vk, 0) } } });
    public static void KeyUp(ushort vk) => Send(new INPUT { type = 1, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKey(vk, 0), dwFlags = KEYEVENTF_KEYUP } } });
}
