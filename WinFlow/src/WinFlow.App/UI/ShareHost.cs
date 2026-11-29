using System.Windows;
using System.Windows.Interop;

namespace WinFlow.App.UI;

/// <summary>An invisible top-level window that owns the Windows share sheet.</summary>
internal static class ShareHost
{
    private static Window? window;

    public static IntPtr Handle
    {
        get
        {
            window ??= new Window
            {
                Width = 1, Height = 1, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = true,
                AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent, Title = "WinFlow Share",
            };
            if (!window.IsVisible)
            {
                Interop.Native.GetCursorPos(out var p);
                window.Left = p.X;
                window.Top = p.Y;
                window.Show();
            }
            return new WindowInteropHelper(window).EnsureHandle();
        }
    }
}
