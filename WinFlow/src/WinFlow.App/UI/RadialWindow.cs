using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using WinFlow.App.Interop;
using WinFlow.App.Menu;
using WinFlow.Core.Formats;
using WinFlow.Core.Radial;

namespace WinFlow.App.UI;

/// <summary>
/// The radial menu: a transparent, non-activating window centred on the
/// pointer. It is an OLE drop target; Explorer reports the dragged files
/// to it. Effects are only ever Copy or None — never Move — so Explorer
/// never deletes a source file because of WinFlow.
/// </summary>
internal sealed class RadialWindow : Window
{
    public const double Size = 400;          // DIP; wheel plus pointer tolerance
    private const double Center = Size / 2;

    private readonly Canvas canvas = new() { Width = Size, Height = Size };
    private readonly Canvas wheel = new() { Width = Size, Height = Size };
    private readonly ScaleTransform scale = new(1, 1, Center, Center);
    private readonly List<Path> segmentShapes = [];
    private readonly List<FrameworkElement> segmentLabels = [];
    private IReadOnlyList<RadialItem> items = [];
    private int highlighted = -1;

    public event Action<string[]>? FilesEntered;
    public event Action<int>? Dropped;
    /// <summary>The segment under the pointer changed (−1 = centre or outside).</summary>
    public event Action<int>? HoverChanged;
    public event Action? DragLeft;

    public RadialLayout Layout { get; private set; } = new(0);
    public IReadOnlyList<RadialItem> Items => items;

    public RadialWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        AllowDrop = true;
        Width = Size;
        Height = Size;
        Title = "WinFlow";

        // Near-invisible disc: alpha 1/255 keeps the area hit-testable for
        // OLE drag & drop while the menu is still hidden (probing).
        canvas.Children.Add(new Ellipse { Width = Size, Height = Size, Fill = Theme.Brush(Color.FromArgb(1, 0, 0, 0)) });
        wheel.RenderTransform = scale;
        wheel.Opacity = 0;
        wheel.Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Direction = 270, Opacity = 0.28, Color = Colors.Black };
        canvas.Children.Add(wheel);
        Content = canvas;

        SourceInitialized += (_, _) => Native.MakeNonActivating(new WindowInteropHelper(this).Handle);
        DragEnter += OnDragEnter;
        DragOver += OnDragOver;
        DragLeave += (_, e) => { e.Effects = DragDropEffects.None; e.Handled = true; Highlight(-1); DragLeft?.Invoke(); };
        Drop += OnDrop;
    }

    public IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();

    /// <summary>Centres the window on a physical screen point (any monitor, any DPI).</summary>
    public void PlaceAt(Native.POINT point)
    {
        var menu = AppState.Settings.MenuScale;
        canvas.LayoutTransform = new ScaleTransform(menu, menu);
        Width = Size * menu;
        Height = Size * menu;
        var s = Native.ScaleAt(point) * menu;
        var px = (int)Math.Round(Size * s);
        var x = point.X - px / 2;
        var y = point.Y - px / 2;
        // Keep the ring (not the invisible margin) on the monitor so every
        // segment stays reachable near screen edges.
        var monitor = Native.Monitors().FirstOrDefault(m => point.X >= m.Bounds.Left && point.X < m.Bounds.Right &&
                                                            point.Y >= m.Bounds.Top && point.Y < m.Bounds.Bottom);
        if (monitor.Bounds.Width > 0)
        {
            var ring = (int)Math.Round((new RadialLayout(1).OuterRadius + 8) * s);
            var half = px / 2;
            x = Math.Clamp(x, monitor.Bounds.Left - half + ring, monitor.Bounds.Right - half - ring);
            y = Math.Clamp(y, monitor.Bounds.Top - half + ring, monitor.Bounds.Bottom - half - ring);
        }
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, x, y, px, px, Native.SWP_NOACTIVATE);
    }

    // MARK: Content

    public void ShowItems(IReadOnlyList<RadialItem> newItems, string title, string detail)
    {
        items = newItems;
        Layout = new RadialLayout(items.Count);
        highlighted = -2;   // forces a hover report on the next pointer move
        wheel.Children.Clear();
        segmentShapes.Clear();
        segmentLabels.Clear();

        if (items.Count == 0)
        {
            var ring = new Path
            {
                Data = RingGeometry(0, 2 * Math.PI - 0.0001),
                Fill = Theme.Brush(Theme.SegmentFill),
                Stroke = Theme.Brush(Theme.SegmentStroke),
                StrokeThickness = 1,
            };
            wheel.Children.Add(ring);
        }
        for (var i = 0; i < items.Count; i++)
        {
            var (start, end) = Layout.SegmentAngles(i);
            var shape = new Path
            {
                Data = RingGeometry(start, end),
                Fill = Theme.Brush(Theme.SegmentFill),
                Stroke = Theme.Brush(Theme.SegmentStroke),
                StrokeThickness = 1,
                StrokeLineJoin = PenLineJoin.Round,
            };
            segmentShapes.Add(shape);
            wheel.Children.Add(shape);
            var label = Label(items[i]);
            var (lx, ly) = Layout.LabelCenter(i);
            label.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, Center + lx - label.DesiredSize.Width / 2);
            Canvas.SetTop(label, Center + ly - label.DesiredSize.Height / 2);
            segmentLabels.Add(label);
            wheel.Children.Add(label);
        }

        // Centre: mode and file summary; also the cancel zone.
        var disc = new Ellipse
        {
            Width = Layout.InnerRadius * 2 - 14,
            Height = Layout.InnerRadius * 2 - 14,
            Fill = Theme.Brush(Theme.SegmentFill),
            Stroke = Theme.Brush(Theme.SegmentStroke),
            StrokeThickness = 1,
        };
        Canvas.SetLeft(disc, Center - disc.Width / 2);
        Canvas.SetTop(disc, Center - disc.Height / 2);
        wheel.Children.Add(disc);
        // New elements every time: a WPF element can only have one parent.
        var centerTitle = new TextBlock();
        var centerDetail = new TextBlock();
        centerTitle.Text = title;
        centerTitle.FontFamily = Theme.UiFont;
        centerTitle.FontSize = 12;
        centerTitle.FontWeight = FontWeights.SemiBold;
        centerTitle.Foreground = Theme.Brush(Theme.Text);
        centerDetail.Text = items.Count == 0 ? "Nothing available" : detail;
        centerDetail.FontFamily = Theme.UiFont;
        centerDetail.FontSize = 10;
        centerDetail.Foreground = Theme.Brush(Theme.SecondaryText);
        var stack = new StackPanel { Width = 84, Children = { centerTitle, centerDetail } };
        centerTitle.HorizontalAlignment = HorizontalAlignment.Center;
        centerDetail.HorizontalAlignment = HorizontalAlignment.Center;
        centerDetail.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Measure(new System.Windows.Size(84, double.PositiveInfinity));
        Canvas.SetLeft(stack, Center - 42);
        Canvas.SetTop(stack, Center - stack.DesiredSize.Height / 2);
        wheel.Children.Add(stack);
    }

    private static FrameworkElement Label(RadialItem item)
    {
        var stack = new StackPanel { Width = 76, IsHitTestVisible = false };
        stack.Children.Add(new TextBlock
        {
            Text = item.Glyph,
            FontFamily = Theme.IconFont,
            FontSize = 15,
            Foreground = Theme.Brush(Theme.Text),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 2),
        });
        stack.Children.Add(new TextBlock
        {
            Text = item.Label,
            FontFamily = Theme.UiFont,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Text),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var caption = item.Caption ?? item.Status switch
        {
            SupportStatus.Limited => "LIMITED",
            SupportStatus.BestEffort => "BEST EFFORT",
            _ => null,
        };
        if (caption is not null)
        {
            stack.Children.Add(new TextBlock
            {
                Text = caption,
                FontFamily = Theme.UiFont,
                FontSize = 8.5,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.Brush(Theme.SecondaryText),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }
        return stack;
    }

    /// <summary>Annular sector between two clockwise-from-top angles.</summary>
    private Geometry RingGeometry(double start, double end)
    {
        var inner = Layout.InnerRadius;
        var outer = Layout.OuterRadius;
        Point P(double r, double a) => new(Center + r * Math.Sin(a), Center - r * Math.Cos(a));
        var large = end - start > Math.PI;
        var figure = new PathFigure { StartPoint = P(outer, start), IsClosed = true };
        figure.Segments.Add(new ArcSegment(P(outer, end), new System.Windows.Size(outer, outer), 0, large, SweepDirection.Clockwise, true));
        figure.Segments.Add(new LineSegment(P(inner, end), true));
        figure.Segments.Add(new ArcSegment(P(inner, start), new System.Windows.Size(inner, inner), 0, large, SweepDirection.Counterclockwise, true));
        var geometry = new PathGeometry([figure]);
        geometry.Freeze();
        return geometry;
    }

    public void Highlight(int index)
    {
        if (index == highlighted) return;
        highlighted = index;
        HoverChanged?.Invoke(index);
        for (var i = 0; i < segmentShapes.Count; i++)
        {
            var on = i == index;
            segmentShapes[i].Fill = Theme.Brush(on ? Theme.Accent : Theme.SegmentFill);
            foreach (var text in ((Panel)segmentLabels[i]).Children.OfType<TextBlock>())
                text.Foreground = Theme.Brush(on ? Colors.White : (text.FontSize < 9 ? Theme.SecondaryText : Theme.Text));
            var grow = on ? 1.04 : 1.0;
            var transform = new ScaleTransform(1, 1, Center, Center);
            segmentShapes[i].RenderTransform = transform;
            var animation = new DoubleAnimation(grow, TimeSpan.FromMilliseconds(160)) { EasingFunction = new SpringEase { Damping = 0.8 } };
            transform.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            transform.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
    }

    // MARK: Visibility

    public bool IsRevealed { get; private set; }

    public void Reveal()
    {
        IsRevealed = true;
        var settings = AppState.Settings;
        var speed = settings.Animations ? settings.AnimationSpeed : 0;
        TimeSpan Ms(double ms) => speed <= 0 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(ms / speed);
        var spring = new SpringEase { Damping = 0.78 };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(speed <= 0 ? 1 : 0.9, 1, Ms(300)) { EasingFunction = spring });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(speed <= 0 ? 1 : 0.9, 1, Ms(300)) { EasingFunction = spring });
        wheel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(140)));
    }

    public void Conceal(bool animated, Action? done = null)
    {
        IsRevealed = false;
        if (!animated || wheel.Opacity == 0 || !AppState.Settings.Animations)
        {
            wheel.BeginAnimation(OpacityProperty, null);
            wheel.Opacity = 0;
            done?.Invoke();
            return;
        }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
        fade.Completed += (_, _) => done?.Invoke();
        wheel.BeginAnimation(OpacityProperty, fade);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, TimeSpan.FromMilliseconds(120)));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, TimeSpan.FromMilliseconds(120)));
    }

    // MARK: OLE drag & drop

    private int SegmentFor(DragEventArgs e)
    {
        var p = e.GetPosition(canvas);
        return IsRevealed ? Layout.SegmentAt(p.X - Center, p.Y - Center) : -1;
    }

    private static DragDropEffects Safe(DragEventArgs e) =>
        (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy
        : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link
        : DragDropEffects.None;

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        e.Handled = true;
        try
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                FilesEntered?.Invoke(files);
        }
        catch (Exception ex)
        {
            // COM would swallow this silently; keep it visible.
            Diagnostics.TestLog.Write($"error drag-enter {ex.GetType().Name}: {ex.Message}");
            System.Diagnostics.Trace.TraceError(ex.ToString());
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var index = SegmentFor(e);
        Highlight(index);
        e.Effects = index >= 0 ? Safe(e) : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        var index = SegmentFor(e);
        e.Effects = index >= 0 ? Safe(e) : DragDropEffects.None;
        e.Handled = true;
        // Return to Explorer at once; the work runs afterwards.
        Dispatcher.BeginInvoke(() => Dropped?.Invoke(index));
    }
}

/// <summary>
/// Invisible drop surface over a whole monitor while the radial menu is
/// open: letting go anywhere but on a segment does nothing at all (no
/// Explorer move or copy into whatever folder happens to be below).
/// </summary>
internal sealed class CatchWindow : Window
{
    public event Action? DroppedOutside;

    public CatchWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Theme.Brush(Color.FromArgb(1, 0, 0, 0));
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        AllowDrop = true;
        Title = "WinFlow";
        SourceInitialized += (_, _) => Native.MakeNonActivating(new WindowInteropHelper(this).Handle);
        DragEnter += (_, e) => { e.Effects = DragDropEffects.None; e.Handled = true; };
        DragOver += (_, e) => { e.Effects = DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { e.Effects = DragDropEffects.None; e.Handled = true; DroppedOutside?.Invoke(); };
    }

    public void Cover(Native.RECT bounds)
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, bounds.Left, bounds.Top, bounds.Width, bounds.Height, Native.SWP_NOACTIVATE);
    }
}
