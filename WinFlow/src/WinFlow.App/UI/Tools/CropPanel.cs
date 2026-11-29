using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ImageMagick;
using WinFlow.Core.Files;
using WinFlow.Engines.Tools;
using Orientation = System.Windows.Controls.Orientation;

namespace WinFlow.App.UI.Tools;

/// <summary>
/// Crop: drag a frame on the picture (or its handles), pick an aspect
/// ratio, or type exact pixel values. The darkened area is what goes.
/// </summary>
internal sealed class CropPanel(ClassifiedFile file) : ToolPanel("Crop", "", [file], "Crop")
{
    private MagickImage? preview;
    private int fullWidth, fullHeight;
    private double scale = 1;                 // preview pixels per original pixel
    private Rect selection;                   // original pixels
    private double? aspect;
    private readonly Canvas canvas = new() { ClipToBounds = true };
    private readonly Image image = new() { Stretch = Stretch.Fill };
    private readonly Path shade = new() { Fill = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), IsHitTestVisible = false };
    private readonly Rectangle frame = new() { Stroke = Brushes.White, StrokeThickness = 1.5, Fill = Brushes.Transparent, Cursor = Cursors.SizeAll };
    private readonly List<Thumb> handles = [];
    private readonly TextBox x = NumberBox("crop.x"), y = NumberBox("crop.y"), w = NumberBox("crop.width"), h = NumberBox("crop.height");
    private readonly TextBlock info = new() { FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
    private Point imageOrigin;
    private bool updatingFields;

    protected override string DoneTitle => "Cropped";

    protected override FrameworkElement BuildBody()
    {
        preview = PreviewCopy(File.Path);
        using (var full = ImageTools.LoadUpright(File.Path)) { fullWidth = (int)full.Width; fullHeight = (int)full.Height; }
        image.Source = ToBitmap(preview);
        selection = new Rect(0, 0, fullWidth, fullHeight);

        canvas.Background = Checkerboard();
        canvas.Children.Add(image);
        canvas.Children.Add(shade);
        canvas.Children.Add(frame);
        foreach (var corner in Enumerable.Range(0, 8))
        {
            var t = new Thumb { Width = 12, Height = 12, Tag = corner, Cursor = corner switch { 0 or 3 => Cursors.SizeNWSE, 1 or 2 => Cursors.SizeNESW, 4 or 5 => Cursors.SizeNS, _ => Cursors.SizeWE } };
            t.Template = HandleTemplate();
            t.DragDelta += (_, e) => DragHandle((int)t.Tag, e.HorizontalChange / scale, e.VerticalChange / scale);
            handles.Add(t);
            canvas.Children.Add(t);
        }
        var moving = new Thumb { Cursor = Cursors.SizeAll, Opacity = 0, Template = InvisibleTemplate() };
        moving.DragDelta += (_, e) => Move(e.HorizontalChange / scale, e.VerticalChange / scale);
        canvas.Children.Insert(canvas.Children.IndexOf(frame) + 1, moving);
        frame.Tag = moving;
        canvas.SizeChanged += (_, _) => Layout();

        var ratios = new ComboBox { Width = 130, ItemsSource = new[] { "Free", "Original", "1:1", "4:3", "3:2", "16:9", "9:16", "3:4" }, SelectedIndex = 0 };
        SetId(ratios, "crop.aspect");
        ratios.SelectionChanged += (_, _) => SetAspect((string)ratios.SelectedItem);
        foreach (var box in new[] { x, y, w, h }) box.LostFocus += (_, _) => FromFields();
        foreach (var box in new[] { x, y, w, h }) box.KeyDown += (_, e) => { if (e.Key == Key.Enter) FromFields(); };
        var fields = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        fields.Children.Add(Label("Ratio"));
        fields.Children.Add(ratios);
        foreach (var (label, box) in new[] { ("X", x), ("Y", y), ("Width", w), ("Height", h) })
        {
            fields.Children.Add(new TextBlock { Text = label, Margin = new Thickness(16, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
            fields.Children.Add(box);
        }
        Footnote = "Drag the frame or its corners. The darkened area is removed; the original is not changed.";
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = canvas });
        Grid.SetRow(fields, 1);
        grid.Children.Add(fields);
        Grid.SetRow(info, 2);
        info.Margin = new Thickness(0, 6, 0, 0);
        grid.Children.Add(info);
        UpdateFields();
        return grid;
    }

    private static ControlTemplate HandleTemplate()
    {
        var template = new ControlTemplate(typeof(Thumb));
        var factory = new FrameworkElementFactory(typeof(Border));
        factory.SetValue(Border.BackgroundProperty, Brushes.White);
        factory.SetValue(Border.BorderBrushProperty, Theme.Brush(Theme.Accent));
        factory.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        factory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        template.VisualTree = factory;
        return template;
    }

    private static ControlTemplate InvisibleTemplate()
    {
        var template = new ControlTemplate(typeof(Thumb));
        var factory = new FrameworkElementFactory(typeof(Border));
        factory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        template.VisualTree = factory;
        return template;
    }

    private void Layout()
    {
        if (preview is null || canvas.ActualWidth < 10) return;
        var available = new Size(canvas.ActualWidth - 24, canvas.ActualHeight - 24);
        scale = Math.Min(available.Width / fullWidth, available.Height / fullHeight);
        var size = new Size(fullWidth * scale, fullHeight * scale);
        imageOrigin = new Point((canvas.ActualWidth - size.Width) / 2, (canvas.ActualHeight - size.Height) / 2);
        image.Width = size.Width;
        image.Height = size.Height;
        Canvas.SetLeft(image, imageOrigin.X);
        Canvas.SetTop(image, imageOrigin.Y);
        Draw();
    }

    private void Draw()
    {
        var r = new Rect(imageOrigin.X + selection.X * scale, imageOrigin.Y + selection.Y * scale, selection.Width * scale, selection.Height * scale);
        var whole = new RectangleGeometry(new Rect(imageOrigin.X, imageOrigin.Y, fullWidth * scale, fullHeight * scale));
        shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, whole, new RectangleGeometry(r));
        Place(frame, r);
        Place((FrameworkElement)frame.Tag, r);
        var points = new[]
        {
            r.TopLeft, r.TopRight, r.BottomLeft, r.BottomRight,
            new Point(r.Left + r.Width / 2, r.Top), new Point(r.Left + r.Width / 2, r.Bottom),
            new Point(r.Left, r.Top + r.Height / 2), new Point(r.Right, r.Top + r.Height / 2),
        };
        for (var i = 0; i < handles.Count; i++)
        {
            Canvas.SetLeft(handles[i], points[i].X - 6);
            Canvas.SetTop(handles[i], points[i].Y - 6);
        }
    }

    private static void Place(FrameworkElement element, Rect r)
    {
        Canvas.SetLeft(element, r.X);
        Canvas.SetTop(element, r.Y);
        element.Width = Math.Max(1, r.Width);
        element.Height = Math.Max(1, r.Height);
    }

    private void Move(double dx, double dy)
    {
        selection.X = Math.Clamp(selection.X + dx, 0, fullWidth - selection.Width);
        selection.Y = Math.Clamp(selection.Y + dy, 0, fullHeight - selection.Height);
        Changed();
    }

    private void DragHandle(int corner, double dx, double dy)
    {
        double left = selection.Left, top = selection.Top, right = selection.Right, bottom = selection.Bottom;
        if (corner is 0 or 2 or 6) left = Math.Clamp(left + dx, 0, right - 8);
        if (corner is 1 or 3 or 7) right = Math.Clamp(right + dx, left + 8, fullWidth);
        if (corner is 0 or 1 or 4) top = Math.Clamp(top + dy, 0, bottom - 8);
        if (corner is 2 or 3 or 5) bottom = Math.Clamp(bottom + dy, top + 8, fullHeight);
        var r = new Rect(new Point(left, top), new Point(right, bottom));
        if (aspect is { } ratio)
        {
            // Keep the ratio: the dragged edge leads, the other follows within the image.
            var height = r.Width / ratio;
            if (corner is 4 or 5) { height = r.Height; r.Width = Math.Min(height * ratio, fullWidth - r.X); height = r.Width / ratio; }
            if (corner is 0 or 1 or 4) r.Y = Math.Max(0, r.Bottom - height);
            r.Height = Math.Min(height, fullHeight - r.Y);
            r.Width = r.Height * ratio;
        }
        selection = r;
        Changed();
    }

    private void SetAspect(string choice)
    {
        aspect = choice switch
        {
            "Free" => null,
            "Original" => fullWidth / (double)fullHeight,
            _ => double.Parse(choice.Split(':')[0], CultureInfo.InvariantCulture) / double.Parse(choice.Split(':')[1], CultureInfo.InvariantCulture),
        };
        if (aspect is { } ratio)
        {
            var (cx, cy, cw, ch) = ImageTools.CenteredAspect(fullWidth, fullHeight, ratio);
            selection = new Rect(cx, cy, cw, ch);
        }
        Changed();
    }

    private void Changed()
    {
        Draw();
        UpdateFields();
    }

    private void UpdateFields()
    {
        updatingFields = true;
        var r = Rounded();
        x.Text = r.X.ToString(CultureInfo.InvariantCulture);
        y.Text = r.Y.ToString(CultureInfo.InvariantCulture);
        w.Text = r.Width.ToString(CultureInfo.InvariantCulture);
        h.Text = r.Height.ToString(CultureInfo.InvariantCulture);
        info.Text = $"Result: {r.Width} × {r.Height} px  ·  original {fullWidth} × {fullHeight} px";
        CanRun = r.Width >= 1 && r.Height >= 1 && (r.Width != fullWidth || r.Height != fullHeight);
        updatingFields = false;
    }

    private (int X, int Y, int Width, int Height) Rounded()
    {
        var rx = (int)Math.Round(selection.X);
        var ry = (int)Math.Round(selection.Y);
        return (rx, ry, Math.Min((int)Math.Round(selection.Width), fullWidth - rx), Math.Min((int)Math.Round(selection.Height), fullHeight - ry));
    }

    private void FromFields()
    {
        if (updatingFields) return;
        if (!int.TryParse(x.Text, out var nx) || !int.TryParse(y.Text, out var ny) || !int.TryParse(w.Text, out var nw) || !int.TryParse(h.Text, out var nh))
        {
            ShowError("Enter whole numbers for X, Y, width and height.");
            return;
        }
        nx = Math.Clamp(nx, 0, fullWidth - 1);
        ny = Math.Clamp(ny, 0, fullHeight - 1);
        selection = new Rect(nx, ny, Math.Clamp(nw, 1, fullWidth - nx), Math.Clamp(nh, 1, fullHeight - ny));
        ShowError(null);
        Changed();
    }

    protected override async Task<IReadOnlyList<string>> RunAsync(CancellationToken cancellation)
    {
        FromFields();
        var r = Rounded();
        return [await ImageTools.CropAsync(File, r.X, r.Y, r.Width, r.Height, cancellation)];
    }

    protected override void OnClosed(EventArgs e)
    {
        preview?.Dispose();
        base.OnClosed(e);
    }
}
