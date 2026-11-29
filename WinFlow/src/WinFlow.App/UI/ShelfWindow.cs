using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using WinFlow.App.Diagnostics;
using WinFlow.App.Interop;

namespace WinFlow.App.UI;

/// <summary>
/// "Float": a floating shelf that collects files from anywhere and hands
/// them out again by dragging. It stores references only (no copies), keeps
/// them across restarts and never moves an original (Copy/Link only).
/// </summary>
internal sealed class ShelfWindow : Window
{
    public static ShelfWindow Shared { get; } = new();

    private readonly List<string> items = [];
    private readonly StackPanel list = new();
    private readonly TextBlock header = new();
    private static readonly string StorePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinFlow", "shelf.json");
    private Point? dragStart;

    public IReadOnlyList<string> Items => items;

    private ShelfWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        AllowDrop = true;
        Title = "WinFlow Shelf";
        SizeToContent = SizeToContent.Height;
        Width = 260;
        SourceInitialized += (_, _) => Native.MakeNonActivating(new WindowInteropHelper(this).Handle);
        Drop += (_, e) =>
        {
            e.Effects = DragDropEffects.Copy;   // the shelf only remembers; nothing is moved
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Add(files);
            e.Handled = true;
        };
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Content = BuildCard();
        Restore();
    }

    private FrameworkElement BuildCard()
    {
        header.FontFamily = Theme.UiFont;
        header.FontSize = 12.5;
        header.FontWeight = FontWeights.SemiBold;
        header.Foreground = Theme.Brush(Theme.Text);
        header.VerticalAlignment = VerticalAlignment.Center;
        var clear = SmallButton("", "Clear the shelf", (_, _) => Clear());
        var close = SmallButton("", "Hide the shelf (items stay)", (_, _) => Hide());
        var bar = new DockPanel { Margin = new Thickness(12, 8, 6, 6), LastChildFill = true, Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(clear, Dock.Right);
        bar.Children.Add(close);
        bar.Children.Add(clear);
        bar.Children.Add(header);
        bar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        var scroll = new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(6, 0, 6, 8) };
        var stack = new StackPanel { Children = { bar, scroll } };
        return new Border
        {
            Margin = new Thickness(12),
            CornerRadius = new CornerRadius(8),
            Background = Theme.Brush(Theme.IsDark ? Color.FromArgb(0xF2, 0x2B, 0x2B, 0x2D) : Color.FromArgb(0xF7, 0xFB, 0xFB, 0xFC)),
            BorderBrush = Theme.Brush(Theme.SegmentStroke),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = 0.22 },
            Child = stack,
        };
    }

    private static Button SmallButton(string glyph, string tip, RoutedEventHandler click)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 11 },
            ToolTip = tip, Width = 26, Height = 26, Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false,
        };
        b.Click += click;
        return b;
    }

    public void Add(IEnumerable<string> paths)
    {
        foreach (var p in paths.Select(Path.GetFullPath))
            if (!items.Contains(p, StringComparer.OrdinalIgnoreCase) && (File.Exists(p) || Directory.Exists(p))) items.Add(p);
        Refresh();
        Save();
        ShowAtCorner();
        TestLog.Write($"shelf items={items.Count}");
    }

    private void Remove(string path)
    {
        items.Remove(path);
        Refresh();
        Save();
        if (items.Count == 0) Hide();
        TestLog.Write($"shelf items={items.Count}");
    }

    private void Clear()
    {
        items.Clear();
        Refresh();
        Save();
        Hide();
        TestLog.Write("shelf items=0");
    }

    private void Refresh()
    {
        header.Text = items.Count == 1 ? "Shelf · 1 item" : $"Shelf · {items.Count} items";
        list.Children.Clear();
        foreach (var path in items) list.Children.Add(Row(path));
    }

    private FrameworkElement Row(string path)
    {
        var icon = new Image { Source = FileIcon(path), Width = 24, Height = 24, Margin = new Thickness(4, 0, 8, 0) };
        var name = new TextBlock
        {
            Text = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)), FontFamily = Theme.UiFont, FontSize = 12,
            Foreground = Theme.Brush(Theme.Text), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = path,
        };
        var remove = SmallButton("", "Remove from the shelf", (_, _) => Remove(path));
        remove.Visibility = Visibility.Hidden;
        var grid = new Grid { Height = 34, Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = path };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(icon);
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        Grid.SetColumn(remove, 2);
        grid.Children.Add(remove);
        var row = new Border { CornerRadius = new CornerRadius(4), Child = grid, Padding = new Thickness(2) };
        row.MouseEnter += (_, _) => { row.Background = Theme.Brush(Color.FromArgb(0x14, 0x80, 0x80, 0x80)); remove.Visibility = Visibility.Visible; };
        row.MouseLeave += (_, _) => { row.Background = Brushes.Transparent; remove.Visibility = Visibility.Hidden; };
        row.PreviewMouseLeftButtonDown += (_, e) => dragStart = e.GetPosition(this);
        row.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || dragStart is not { } start) return;
            var d = e.GetPosition(this) - start;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragStart = null;
            DragOut(path);
        };
        return row;
    }

    /// <summary>Drag a file from the shelf: a real file drop, Copy or Link only — never Move.</summary>
    private void DragOut(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) { Remove(path); return; }
        var data = new DataObject(DataFormats.FileDrop, new[] { path });
        TestLog.Write("shelf drag-out");
        var effect = DragDrop.DoDragDrop(this, data, DragDropEffects.Copy | DragDropEffects.Link);
        TestLog.Write($"shelf drag-done effect={effect}");
    }

    private static ImageSource? FileIcon(string path)
    {
        try
        {
            if (Directory.Exists(path)) return null;
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null) return null;
            var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void ShowAtCorner()
    {
        if (IsVisible) return;
        Show();
        UpdateLayout();
        Native.GetCursorPos(out var cursor);
        var monitor = Native.Monitors().FirstOrDefault(m => cursor.X >= m.Bounds.Left && cursor.X < m.Bounds.Right &&
                                                            cursor.Y >= m.Bounds.Top && cursor.Y < m.Bounds.Bottom);
        if (monitor.Bounds.Width == 0) monitor = Native.Monitors()[0];
        var w = (int)(ActualWidth * monitor.Scale);
        var h = (int)(ActualHeight * monitor.Scale);
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, Native.HWND_TOPMOST,
            monitor.Bounds.Right - w - (int)(16 * monitor.Scale), monitor.Bounds.Bottom - h - (int)(64 * monitor.Scale), w, h, Native.SWP_NOACTIVATE);
    }

    public void Toggle()
    {
        if (IsVisible) Hide();
        else if (items.Count > 0) ShowAtCorner();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            File.WriteAllText(StorePath, JsonSerializer.Serialize(items));
        }
        catch (IOException) { }
    }

    private void Restore()
    {
        try
        {
            if (!File.Exists(StorePath)) return;
            var saved = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(StorePath)) ?? [];
            items.AddRange(saved.Where(p => File.Exists(p) || Directory.Exists(p)));
            Refresh();
        }
        catch (Exception e) when (e is IOException or JsonException) { }
    }

    public void ShowIfNotEmpty()
    {
        if (items.Count > 0) ShowAtCorner();
    }
}
