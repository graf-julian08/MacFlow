using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ImageMagick;
using WinFlow.Core.Files;
using WinFlow.Engines.Tools;
using Orientation = System.Windows.Controls.Orientation;
using TextAlignment = System.Windows.TextAlignment;

namespace WinFlow.App.UI.Tools;

/// <summary>A preview area that shows a bitmap fitted and centred.</summary>
internal sealed class PreviewBox : Border
{
    public readonly Image Image = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
    public PreviewBox(Brush background)
    {
        CornerRadius = new CornerRadius(6);
        Background = background;
        Padding = new Thickness(12);
        Child = Image;
        ClipToBounds = true;
    }
}

/// <summary>Rotate and flip with a live preview; steps add up.</summary>
internal sealed class RotatePanel(ClassifiedFile file) : ToolPanel("Rotate", "", [file], "Save")
{
    private MagickImage? original;
    private readonly List<RotateOperation> steps = [];
    private readonly PreviewBox preview = new(Brushes.Transparent);
    private readonly TextBlock info = new() { FontSize = 12, Opacity = 0.7, Margin = new Thickness(0, 8, 0, 0) };

    protected override string DoneTitle => "Rotated";

    protected override FrameworkElement BuildBody()
    {
        original = PreviewCopy(File.Path, 1000);
        preview.Background = Checkerboard();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (op, glyph, text, id) in new[]
        {
            (RotateOperation.Left90, "", "90° left", "rotate.left"), (RotateOperation.Right90, "", "90° right", "rotate.right"),
            (RotateOperation.Rotate180, "", "180°", "rotate.180"), (RotateOperation.FlipHorizontal, "", "Flip ⇋", "rotate.flipH"),
            (RotateOperation.FlipVertical, "", "Flip ⇵", "rotate.flipV"),
        })
        {
            var b = new Button { Content = text, MinWidth = 90, Height = 32, Margin = new Thickness(4, 0, 4, 0) };
            SetId(b, id);
            b.Click += (_, _) => { steps.Add(op); Render(); };
            bar.Children.Add(b);
        }
        var reset = new Button { Content = "Reset", MinWidth = 70, Height = 32, Margin = new Thickness(12, 0, 0, 0) };
        reset.Click += (_, _) => { steps.Clear(); Render(); };
        bar.Children.Add(reset);
        Footnote = File.Format?.Id == "jpg"
            ? "JPEG: only the orientation flag changes — no quality is lost."
            : "Saved as a new file; the original is not changed.";
        Render();
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(preview);
        Grid.SetRow(bar, 1);
        grid.Children.Add(bar);
        Grid.SetRow(info, 2);
        grid.Children.Add(info);
        return grid;
    }

    private void Render()
    {
        if (original is null) return;
        using var copy = (MagickImage)original.Clone();
        foreach (var op in steps)
        {
            switch (op)
            {
                case RotateOperation.Left90: copy.Rotate(270); break;
                case RotateOperation.Right90: copy.Rotate(90); break;
                case RotateOperation.Rotate180: copy.Rotate(180); break;
                case RotateOperation.FlipHorizontal: copy.Flop(); break;
                case RotateOperation.FlipVertical: copy.Flip(); break;
            }
        }
        preview.Image.Source = ToBitmap(copy);
        var neutral = steps.Aggregate(ImageMagick.Orientation.TopLeft, ImageTools.Compose) == ImageMagick.Orientation.TopLeft;
        info.Text = steps.Count == 0 ? "Choose a rotation." : neutral ? "These steps cancel each other out." : $"{steps.Count} step(s) — saved as one change.";
        CanRun = !neutral;
    }

    protected override async Task<IReadOnlyList<string>> RunAsync(CancellationToken cancellation) =>
        [await ImageTools.RotateAsync(File, steps.ToList(), cancellation)];

    protected override void OnClosed(EventArgs e) { original?.Dispose(); base.OnClosed(e); }
}

/// <summary>Enhance: eight sliders with a live preview and before/after.</summary>
internal sealed class EnhancePanel(ClassifiedFile file) : ToolPanel("Enhance", "", [file], "Save", 900, 620)
{
    private MagickImage? original;
    private readonly PreviewBox preview = new(Brushes.Transparent);
    private readonly Dictionary<string, Slider> sliders = [];
    private readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(70) };
    private CancellationTokenSource? renderCts;

    protected override string DoneTitle => "Enhanced";

    private static readonly (string Key, string Label, double Min, double Max, double Step)[] Controls =
    [
        ("Brightness", "Brightness", -100, 100, 1), ("Contrast", "Contrast", -100, 100, 1), ("Saturation", "Saturation", -100, 100, 1),
        ("Sharpness", "Sharpness", 0, 100, 1), ("Exposure", "Exposure", -2, 2, 0.05), ("Temperature", "Temperature", -100, 100, 1),
        ("Shadows", "Shadows", -100, 100, 1), ("Highlights", "Highlights", -100, 100, 1),
    ];

    protected override FrameworkElement BuildBody()
    {
        original = PreviewCopy(File.Path, 1000);
        preview.Background = Checkerboard();
        preview.Image.Source = ToBitmap(original);
        // Right margin keeps the values clear of the scroll bar.
        var panel = new StackPanel { Width = 250, Margin = new Thickness(16, 0, 18, 0) };
        foreach (var (key, label, min, max, step) in Controls)
        {
            var value = new TextBlock { Width = 44, TextAlignment = TextAlignment.Right, FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
            var slider = SliderFor("enhance." + key.ToLowerInvariant(), min, max, 0, step);
            slider.ValueChanged += (_, _) =>
            {
                value.Text = step < 1 ? slider.Value.ToString("+0.00;-0.00;0", CultureInfo.InvariantCulture) : slider.Value.ToString("+0;-0;0", CultureInfo.InvariantCulture);
                debounce.Stop();
                debounce.Start();
            };
            slider.MouseDoubleClick += (_, _) => slider.Value = 0;
            value.Text = "0";
            sliders[key] = slider;
            var head = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            DockPanel.SetDock(value, Dock.Right);
            head.Children.Add(value);
            head.Children.Add(new TextBlock { Text = label, FontSize = 12.5 });
            panel.Children.Add(head);
            panel.Children.Add(slider);
        }
        var compare = new Button { Content = "Hold to compare", Height = 30, Margin = new Thickness(0, 16, 0, 0) };
        compare.PreviewMouseLeftButtonDown += (_, _) => preview.Image.Source = ToBitmap(original);
        compare.PreviewMouseLeftButtonUp += (_, _) => Render();
        var reset = new Button { Content = "Reset all", Height = 30, Margin = new Thickness(0, 8, 0, 0) };
        reset.Click += (_, _) => { foreach (var s in sliders.Values) s.Value = 0; };
        panel.Children.Add(compare);
        panel.Children.Add(reset);
        debounce.Tick += (_, _) => { debounce.Stop(); Render(); };
        Footnote = "Double-click a slider to reset it. Saved as a new file; the original is not changed.";
        CanRun = false;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(preview);
        Grid.SetColumn(panel, 1);
        grid.Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetColumn(grid.Children[1], 1);
        return grid;
    }

    private Adjustments Current() => new()
    {
        Brightness = sliders["Brightness"].Value, Contrast = sliders["Contrast"].Value, Saturation = sliders["Saturation"].Value,
        Sharpness = sliders["Sharpness"].Value, Exposure = sliders["Exposure"].Value, Temperature = sliders["Temperature"].Value,
        Shadows = sliders["Shadows"].Value, Highlights = sliders["Highlights"].Value,
    };

    private async void Render()
    {
        if (original is null) return;
        var adjustments = Current();
        CanRun = !adjustments.IsNeutral;
        renderCts?.Cancel();
        renderCts = new CancellationTokenSource();
        var token = renderCts.Token;
        var source = original;
        try
        {
            var bitmap = await Task.Run(() =>
            {
                using var copy = (MagickImage)source.Clone();
                ImageTools.ApplyAdjustments(copy, adjustments);
                return ToBitmap(copy);
            }, token);
            if (!token.IsCancellationRequested) preview.Image.Source = bitmap;
        }
        catch (OperationCanceledException) { }
    }

    protected override async Task<IReadOnlyList<string>> RunAsync(CancellationToken cancellation) =>
        [await ImageTools.AdjustAsync(File, Current(), cancellation)];

    protected override void OnClosed(EventArgs e) { renderCts?.Cancel(); original?.Dispose(); base.OnClosed(e); }
}
