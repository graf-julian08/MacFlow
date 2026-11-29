using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;
using Orientation = System.Windows.Controls.Orientation;
using WinFlow.App.Diagnostics;
using WinFlow.App.Interop;
using WinFlow.Core.Files;

namespace WinFlow.App.UI.Tools;

/// <summary>
/// Frame of every tool popup (MacFlow's ToolChrome for Windows): header with
/// icon, title and file name; the tool's content; a footer with a note,
/// Cancel and the orange primary button. Work runs off the UI thread and
/// can be cancelled; errors stay in the panel so the user can adjust.
/// </summary>
internal abstract class ToolPanel : Window
{
    protected readonly IReadOnlyList<ClassifiedFile> Files;
    protected ClassifiedFile File => Files[0];
    private readonly Button primary = new();
    private readonly Button cancel = new() { Content = "Cancel", MinWidth = 96, Height = 32, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
    private readonly ProgressBar progress = new() { Width = 120, Height = 4, IsIndeterminate = true, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock footnote = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
    private CancellationTokenSource? running;

    protected ToolPanel(string tool, string glyph, IReadOnlyList<ClassifiedFile> files, string primaryTitle, double width = 760, double height = 580)
    {
        Files = files;
        Title = $"{tool} — {(files.Count == 1 ? Path.GetFileName(files[0].Path) : $"{files.Count} files")}";
        Width = width;
        Height = height;
        MinWidth = 520;
        MinHeight = 360;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = Theme.UiFont;
        primary.Content = primaryTitle;
        primary.MinWidth = 110;
        primary.Height = 32;
        primary.Margin = new Thickness(8, 0, 0, 0);
        primary.IsDefault = true;
        primary.Background = Theme.Brush(Theme.Accent);
        primary.Foreground = Brushes.White;
        primary.BorderThickness = new Thickness(0);
        primary.SetValue(AutomationPropertiesName, "primary");
        primary.Click += async (_, _) => await RunPrimary();
        cancel.SetValue(AutomationPropertiesName, "cancel");
        cancel.Click += (_, _) => CancelOrClose();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CancelOrClose(); e.Handled = true; } };
        Loaded += (_, _) => { PlaceNearPointer(); Activate(); };
        Content = Layout(tool, glyph);
    }

    private static readonly DependencyProperty AutomationPropertiesName = System.Windows.Automation.AutomationProperties.AutomationIdProperty;

    private Grid Layout(string tool, string glyph)
    {
        var icon = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Theme.Brush(Theme.Accent), Margin = new Thickness(0, 0, 10, 0),
            Child = new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = tool, FontSize = 15, FontWeight = FontWeights.SemiBold });
        titles.Children.Add(new TextBlock { Text = Files.Count == 1 ? Path.GetFileName(File.Path) : $"{Files.Count} files", FontSize = 12, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis });
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 16, 20, 12), Children = { icon, titles } };
        var footer = new DockPanel { Margin = new Thickness(20, 8, 20, 16), LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { progress, cancel, primary } };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(footnote);
        var body = new Grid { Margin = new Thickness(20, 0, 20, 0) };
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var content = BuildBody();
        body.Children.Add(content);
        Grid.SetRow(error, 1);
        body.Children.Add(error);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(header);
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        return root;
    }

    /// <summary>The tool's controls and preview.</summary>
    protected abstract FrameworkElement BuildBody();

    /// <summary>Does the work; returns the created files.</summary>
    protected abstract Task<IReadOnlyList<string>> RunAsync(CancellationToken cancellation);

    /// <summary>Title of the success notice.</summary>
    protected abstract string DoneTitle { get; }

    protected string Footnote { set => footnote.Text = value; }

    protected bool CanRun { set => primary.IsEnabled = value; }

    protected void ShowError(string? message)
    {
        error.Text = message ?? "";
        error.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task RunPrimary()
    {
        if (running is not null || !primary.IsEnabled) return;
        ShowError(null);
        running = new CancellationTokenSource();
        primary.IsEnabled = false;
        progress.Visibility = Visibility.Visible;
        cancel.Content = "Stop";
        try
        {
            var outputs = await RunAsync(running.Token);
            TestLog.Write($"tool-done tool={GetType().Name} outputs={string.Join('|', outputs)}");
            Close();
            StatusToast.Shared.ShowSuccess(DoneTitle, outputs.Count == 1 ? Path.GetFileName(outputs[0]) : $"{outputs.Count} new files", outputs);
        }
        catch (OperationCanceledException)
        {
            TestLog.Write($"tool-cancelled tool={GetType().Name}");
            ShowError("Stopped. Nothing was saved.");
        }
        catch (Exception e)
        {
            TestLog.Write($"tool-error tool={GetType().Name} {e.GetType().Name}: {e.Message}");
            ShowError(e.Message);
        }
        finally
        {
            running?.Dispose();
            running = null;
            if (IsLoaded)
            {
                primary.IsEnabled = true;
                progress.Visibility = Visibility.Collapsed;
                cancel.Content = "Cancel";
            }
        }
    }

    private void CancelOrClose()
    {
        if (running is not null) running.Cancel();
        else Close();
    }

    private void PlaceNearPointer()
    {
        Native.GetCursorPos(out var cursor);
        var monitor = Native.Monitors().FirstOrDefault(m => cursor.X >= m.Bounds.Left && cursor.X < m.Bounds.Right && cursor.Y >= m.Bounds.Top && cursor.Y < m.Bounds.Bottom);
        if (monitor.Bounds.Width == 0) return;
        var w = (int)(ActualWidth * monitor.Scale);
        var h = (int)(ActualHeight * monitor.Scale);
        var x = Math.Clamp(cursor.X - w / 2, monitor.Bounds.Left + 12, monitor.Bounds.Right - w - 12);
        var y = Math.Clamp(cursor.Y - h / 2, monitor.Bounds.Top + 12, monitor.Bounds.Bottom - h - 12);
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER);
    }

    // MARK: Shared controls

    protected static TextBlock Label(string text) => new() { Text = text, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };

    protected static Slider SliderFor(string id, double min, double max, double value, double step = 1)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, SmallChange = step, LargeChange = step * 10, IsSnapToTickEnabled = step >= 1, TickFrequency = step, VerticalAlignment = VerticalAlignment.Center };
        slider.SetValue(AutomationPropertiesName, id);
        return slider;
    }

    protected static TextBox NumberBox(string id, double width = 80)
    {
        var box = new TextBox { Width = width, VerticalContentAlignment = VerticalAlignment.Center, Height = 30 };
        box.SetValue(AutomationPropertiesName, id);
        return box;
    }

    protected static void SetId(FrameworkElement element, string id) => element.SetValue(AutomationPropertiesName, id);

    /// <summary>Raw BGRA pixels → WPF bitmap (fast enough for live previews).</summary>
    protected static BitmapSource ToBitmap(MagickImage image)
    {
        image.Depth = 8;   // bilevel or 16-bit pictures would otherwise export a different byte layout
        var bytes = image.ToByteArray(MagickFormat.Bgra);
        var bitmap = BitmapSource.Create((int)image.Width, (int)image.Height, 96, 96, PixelFormats.Bgra32, null, bytes, (int)image.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Working copy for previews: upright, at most <paramref name="max"/> px.</summary>
    protected static MagickImage PreviewCopy(string path, uint max = 1400)
    {
        var image = WinFlow.Engines.Tools.ImageTools.LoadUpright(path);
        if (image.Width > max || image.Height > max) image.Thumbnail(new MagickGeometry(max, max));
        return image;
    }

    /// <summary>Checkerboard so transparency is visible in previews.</summary>
    protected static Brush Checkerboard()
    {
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2)), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        var dark = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD));
        drawing.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        drawing.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new Rect(8, 8, 8, 8))));
        var brush = new DrawingBrush(drawing) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }

    protected static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} bytes",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / 1024.0 / 1024.0:0.##} MB",
    };
}
