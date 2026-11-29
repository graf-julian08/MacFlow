using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using WinFlow.Core.Files;

namespace WinFlow.App.Actions;

/// <summary>Windows shell integration: shortcuts, Explorer, Terminal.</summary>
internal static class Shell
{
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int max, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder path, int max, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    /// <summary>Creates "Name - Shortcut.lnk" next to the item (Windows' own naming), never overwriting.</summary>
    public static string CreateShortcut(string target)
    {
        var full = Path.GetFullPath(target);
        var folder = Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar))!;
        var path = OutputPaths.Unique(folder, Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar)) + " - Shortcut", "lnk");
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(full);
            link.SetWorkingDirectory(Directory.Exists(full) ? full : folder);
            ((IPersistFile)link).Save(path, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
        if (!File.Exists(path)) throw new IOException("The shortcut was not created.");
        return path;
    }

    /// <summary>Reads a shortcut's target (used to verify a created .lnk).</summary>
    public static string ShortcutTarget(string lnk)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(lnk, 0);
            var sb = new System.Text.StringBuilder(32768);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0x4 /* SLGP_RAWPATH */);
            return sb.ToString();
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr pidl, uint attributesIn, out uint attributesOut);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr[] items, uint flags);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr pv);

    /// <summary>Opens Explorer with the items selected (all items of one folder at once).</summary>
    public static void Reveal(IReadOnlyList<string> paths)
    {
        foreach (var group in paths.GroupBy(p => Path.GetDirectoryName(Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar))))
        {
            if (group.Key is null) continue;
            if (SHParseDisplayName(group.Key, IntPtr.Zero, out var folder, 0, out _) != 0) continue;
            var items = new List<IntPtr>();
            try
            {
                foreach (var p in group)
                    if (SHParseDisplayName(Path.GetFullPath(p), IntPtr.Zero, out var item, 0, out _) == 0) items.Add(item);
                SHOpenFolderAndSelectItems(folder, (uint)items.Count, [.. items], 0);
            }
            finally
            {
                items.ForEach(CoTaskMemFree);
                CoTaskMemFree(folder);
            }
        }
    }

    /// <summary>Windows Terminal in the folder; PowerShell when Terminal is not installed.</summary>
    public static string OpenTerminal(string folder)
    {
        var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "wt.exe");
        if (File.Exists(wt))
        {
            var psi = new ProcessStartInfo(wt) { UseShellExecute = false, WorkingDirectory = folder };
            psi.ArgumentList.Add("-d");
            psi.ArgumentList.Add(folder);
            Process.Start(psi);
            return "Windows Terminal";
        }
        var shell = new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = folder };
        shell.ArgumentList.Add("-NoExit");
        Process.Start(shell);
        return "PowerShell";
    }
}
