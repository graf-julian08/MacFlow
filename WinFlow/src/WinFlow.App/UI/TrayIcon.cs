using System.Windows;
using Forms = System.Windows.Forms;

namespace WinFlow.App.UI;

/// <summary>Notification-area icon: Settings, Shelf, Pause, Quit.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly Forms.ToolStripMenuItem pause;

    public TrayIcon()
    {
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/WinFlow.ico"))?.Stream;
        icon = new Forms.NotifyIcon
        {
            Icon = stream is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(stream),
            Text = "WinFlow — drag a file and hold Shift, Ctrl or Alt",
        };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Settings…", null, (_, _) => SettingsWindow.ShowShared());
        menu.Items.Add("Show Shelf", null, (_, _) => ShelfWindow.Shared.Toggle());
        pause = new Forms.ToolStripMenuItem("Pause WinFlow") { CheckOnClick = true, Checked = AppState.Settings.Paused };
        pause.CheckedChanged += (_, _) => AppState.Update(AppState.Settings with { Paused = pause.Checked });
        menu.Items.Add(pause);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit WinFlow", null, (_, _) => Application.Current.Shutdown());
        icon.ContextMenuStrip = menu;
        icon.DoubleClick += (_, _) => SettingsWindow.ShowShared();
        icon.Visible = AppState.Settings.ShowTrayIcon;
        AppState.Changed += () =>
        {
            icon.Visible = AppState.Settings.ShowTrayIcon;
            pause.Checked = AppState.Settings.Paused;
        };
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
    }
}
