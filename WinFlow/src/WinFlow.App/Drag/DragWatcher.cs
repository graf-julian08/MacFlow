using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using WinFlow.App.Interop;

namespace WinFlow.App.Drag;

/// <summary>
/// Learns when the left mouse button goes down or up anywhere, through
/// Raw Input (RIDEV_INPUTSINK) on a message-only window. This is not a
/// hook: WinFlow sees no keystrokes and no mouse movement, only the left
/// button's transitions, and cannot block or change any input.
/// </summary>
internal sealed class DragWatcher : IDisposable
{
    private static readonly IntPtr MessageOnlyParent = new(-3);
    private readonly HwndSource source;
    private readonly uint headerSize = (uint)Marshal.SizeOf<Native.RAWINPUTHEADER>();

    public event Action? LeftDown;
    public event Action? LeftUp;

    public DragWatcher()
    {
        source = new HwndSource(new HwndSourceParameters("WinFlow.RawInput") { ParentWindow = MessageOnlyParent, WindowStyle = 0 });
        source.AddHook(WndProc);
        Register(Native.RIDEV_INPUTSINK, source.Handle);
    }

    private static void Register(uint flags, IntPtr target)
    {
        var devices = new[] { new Native.RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x02, Flags = flags, Target = target } };
        if (!Native.RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<Native.RAWINPUTDEVICE>()))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Raw input registration failed");
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != Native.WM_INPUT) return IntPtr.Zero;
        uint size = 0;
        Native.GetRawInputData(lParam, Native.RID_INPUT, IntPtr.Zero, ref size, headerSize);
        if (size == 0 || size > 1024) return IntPtr.Zero;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (Native.GetRawInputData(lParam, Native.RID_INPUT, buffer, ref size, headerSize) != size) return IntPtr.Zero;
            var header = Marshal.PtrToStructure<Native.RAWINPUTHEADER>(buffer);
            if (header.Type != Native.RIM_TYPEMOUSE) return IntPtr.Zero;
            // RAWMOUSE: usFlags (2 bytes) + padding, then usButtonFlags at offset 4.
            var buttons = (ushort)Marshal.ReadInt16(buffer, (int)headerSize + 4);
            if ((buttons & Native.RI_MOUSE_LEFT_BUTTON_DOWN) != 0) LeftDown?.Invoke();
            if ((buttons & Native.RI_MOUSE_LEFT_BUTTON_UP) != 0) LeftUp?.Invoke();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
        return IntPtr.Zero;   // never consumes input (DefWindowProc cleans up)
    }

    public void Dispose()
    {
        try { Register(Native.RIDEV_REMOVE, IntPtr.Zero); } catch (Win32Exception) { }
        source.RemoveHook(WndProc);
        source.Dispose();
    }
}
