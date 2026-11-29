using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ImageMagick;
using WinFlow.Core.Files;
using WinFlow.Engines.Tools;
using Orientation = System.Windows.Controls.Orientation;

namespace WinFlow.App.UI.Tools;

/// <summary>Metadata: see every value, edit the common ones, remove location or everything.</summary>
internal sealed class MetadataPanel(ClassifiedFile file) : ToolPanel("Metadata", "", [file], "Save Copy", 820, 640)
{
    private readonly Dictionary<string, TextBox> editors = [];
    private readonly CheckBox removeLocation = new() { Content = "Remove location (GPS) and XMP", Margin = new Thickness(0, 4, 0, 0) };
    private readonly CheckBox removeAll = new() { Content = "Remove all metadata", Margin = new Thickness(0, 4, 0, 0) };
    private List<MetadataEntry> entries = [];

    protected override string DoneTitle => removeAll.IsChecked == true ? "Metadata removed" : "Metadata saved";

    protected override FrameworkElement BuildBody()
    {
        entries = ImageTools.ReadMetadata(File.Path);
        SetId(removeLocation, "metadata.removeLocation");
        SetId(removeAll, "metadata.removeAll");
        var hasLocation = entries.Any(e => e.Group == "Location");
        removeLocation.IsEnabled = hasLocation;
        removeLocation.Content = hasLocation ? "Remove location (GPS) and XMP" : "Remove location (none found)";
        removeAll.Checked += (_, _) => { foreach (var t in editors.Values) t.IsEnabled = false; removeLocation.IsEnabled = false; };
        removeAll.Unchecked += (_, _) => { foreach (var t in editors.Values) t.IsEnabled = true; removeLocation.IsEnabled = hasLocation; };

        var list = new StackPanel();
        foreach (var group in entries.GroupBy(e => e.Group))
        {
            list.Children.Add(new TextBlock { Text = group.Key, FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(0, 12, 0, 4) });
            foreach (var entry in group)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var label = new TextBlock { Text = entry.Label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8, TextTrimming = TextTrimming.CharacterEllipsis };
                if (entry.Sensitive)
                {
                    label.Text += "  •";
                    label.Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
                    label.ToolTip = "Sensitive: can reveal where or with which device the picture was taken.";
                }
                row.Children.Add(label);
                FrameworkElement value;
                if (entry.Editable)
                {
                    var box = new TextBox { Text = entry.Value, Height = 28, VerticalContentAlignment = VerticalAlignment.Center };
                    SetId(box, "metadata." + entry.Key);
                    editors[entry.Key] = box;
                    value = box;
                }
                else
                {
                    value = new TextBox { Text = entry.Value, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
                }
                Grid.SetColumn(value, 1);
                row.Children.Add(value);
                list.Children.Add(row);
            }
        }
        var options = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { removeLocation, removeAll } };
        var writesExif = File.Format?.Id is "jpg" or "tiff" or "webp" or "png" or "avif" or "jxl" or "heic";
        Footnote = writesExif
            ? "Empty fields are removed. Saved as a new file (…-metadata); the original is not changed."
            : $"{File.Format?.Label ?? "This format"} cannot store EXIF: the copy is written as PNG.";
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetRow(options, 1);
        grid.Children.Add(options);
        return grid;
    }

    protected override async Task<IReadOnlyList<string>> RunAsync(CancellationToken cancellation)
    {
        var edits = editors.Where(e => e.Value.Text != entries.First(x => x.Key == e.Key).Value).ToDictionary(e => e.Key, e => e.Value.Text.Trim());
        if (edits.Count == 0 && removeLocation.IsChecked != true && removeAll.IsChecked != true)
            throw new InvalidOperationException("Nothing was changed.");
        return [await ImageTools.WriteMetadataAsync(File, edits, removeLocation.IsChecked == true, removeAll.IsChecked == true, cancellation)];
    }
}

/// <summary>Compress: quality or a target size, with real (measured) sizes.</summary>
internal sealed class CompressPanel(ClassifiedFile file) : ToolPanel("Compress", "", [file], "Compress", 620, 420)
{
    private readonly Slider quality = SliderFor("compress.quality", 10, 95, 75);
    private readonly TextBox target = NumberBox("compress.targetKB", 100);
    private readonly RadioButton byQuality = new() { Content = "Quality", IsChecked = true, GroupName = "mode" };
    private readonly RadioButton bySize = new() { Content = "Target size (KB)", GroupName = "mode" };
    private readonly TextBlock sizes = new() { FontSize = 13, Margin = new Thickness(0, 16, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private string ext = "jpg";
    private long originalSize;
    private int chosenQuality = 75;

    protected override string DoneTitle => "Compressed";

    protected override FrameworkElement BuildBody()
    {
        (ext, _) = ImageTools.OutputFormat(File);
        originalSize = new FileInfo(File.Path).Length;
        SetId(byQuality, "compress.byQuality");
        SetId(bySize, "compress.bySize");
        target.Text = Math.Max(1, originalSize / 1024 / 2).ToString(CultureInfo.InvariantCulture);
        var qualityValue = new TextBlock { Width = 40, VerticalAlignment = VerticalAlignment.Center, TextAlignment = System.Windows.TextAlignment.Right };
        quality.ValueChanged += (_, _) => { qualityValue.Text = ((int)quality.Value).ToString(CultureInfo.InvariantCulture); Schedule(); };
        qualityValue.Text = "75";
        target.TextChanged += (_, _) => Schedule();
        byQuality.Checked += (_, _) => Schedule();
        bySize.Checked += (_, _) => Schedule();
        debounce.Tick += async (_, _) => { debounce.Stop(); await Estimate(); };
        var lossless = ext is "png" or "bmp" or "tiff" or "gif";
        if (lossless)
        {
            bySize.IsEnabled = false;
            quality.IsEnabled = false;
            Footnote = $"{ext.ToUpperInvariant()} is lossless: metadata is removed and the file is packed as tightly as possible.";
        }
        else
        {
            Footnote = "Lower quality means a smaller file. Metadata is removed. The original is not changed.";
        }
        var qualityRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(qualityValue, Dock.Right);
        qualityRow.Children.Add(qualityValue);
        qualityRow.Children.Add(quality);
        var panel = new StackPanel
        {
            Children =
            {
                byQuality, qualityRow,
                new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0), Children = { bySize, new Border { Width = 12 }, target } },
                sizes,
            },
        };
        _ = Estimate();
        return panel;
    }

    private void Schedule() { debounce.Stop(); debounce.Start(); }

    /// <summary>Measures the real encoded size off the UI thread.</summary>
    private async Task Estimate()
    {
        var path = File.Path;
        var format = ext;
        if (format is "png" or "bmp" or "tiff" or "gif")
        {
            sizes.Text = $"Original: {Size(originalSize)}";
            CanRun = true;
            return;
        }
        if (bySize.IsChecked == true)
        {
            if (!long.TryParse(target.Text, out var kb) || kb < 1) { sizes.Text = "Enter a size in KB."; CanRun = false; return; }
            var q = await Task.Run(() => ImageTools.QualityForSize(path, format, kb * 1024));
            if (q is null)
            {
                var smallest = await Task.Run(() => ImageTools.EncodedSize(path, format, 10));
                sizes.Text = $"Original: {Size(originalSize)}\n{kb} KB cannot be reached — the smallest possible is about {Size(smallest)} (quality 10).";
                CanRun = false;
                return;
            }
            chosenQuality = q.Value;
        }
        else
        {
            chosenQuality = (int)quality.Value;
        }
        var size = await Task.Run(() => ImageTools.EncodedSize(path, format, chosenQuality));
        var saving = originalSize > 0 ? 100.0 * (originalSize - size) / originalSize : 0;
        sizes.Text = $"Original: {Size(originalSize)}\nResult: {Size(size)} at quality {chosenQuality}" + (size < originalSize ? $" (−{saving:0}%)" : " — not smaller than the original");
        CanRun = true;
    }

    protected override async Task<IReadOnlyList<string>> RunAsync(CancellationToken cancellation) =>
        [await ImageTools.CompressAsync(File, chosenQuality, cancellation)];
}

/// <summary>Resize by pixels or percent, aspect ratio optional.</summary>
internal sealed class ResizePanel(ClassifiedFile file) : ToolPanel("Resize", "", [file], "Resize", 560, 360)
{
    private readonly TextBox width = NumberBox("resize.width"), height = NumberBox("resize.height");
    private readonly CheckBox keep = new() { Content = "Keep aspect ratio", IsChecked = true, Margin = new Thickness(0, 10, 0, 0) };
    private int w0, h0;
    private bool syncing;

    protected override string DoneTitle => "Resized";

    protected override FrameworkElement BuildBody()
    {
        using (var image = ImageTools.LoadUpright(File.Path)) { w0 = (int)image.Width; h0 = (int)image.Height; }
        width.Text = w0.ToString(CultureInfo.InvariantCulture);
        height.Text = h0.ToString(CultureInfo.InvariantCulture);
        width.TextChanged += (_, _) => Sync(fromWidth: true);
        height.TextChanged += (_, _) => Sync(fromWidth: false);
        var presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var percent in new[] { 25, 50, 75, 200 })
        {
            var b = new Button { Content = $"{percent}%", MinWidth = 64, Height = 30, Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (_, _) => { syncing = true; width.Text = Math.Max(1, w0 * percent / 100).ToString(CultureInfo.InvariantCulture); height.Text = Math.Max(1, h0 * percent / 100).ToString(CultureInfo.InvariantCulture); syncing = false; };
            presets.Children.Add(b);
        }
        Footnote = $"Original: {w0} × {h0} px. High-quality Lanczos resampling; the original is not changed.";
        return new StackPanel
        {
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Children = { Label("Width"), width, new Border { Width = 24 }, Label("Height"), height, Label("px") } },
                keep, presets,
            },
        };
    }

    private void Sync(bool fromWidth)
    {
        if (syncing || keep.IsChecked != true) return;
        syncing = true;
        if (fromWidth && int.TryParse(width.Text, out var w)) height.Text = Math.Max(1, (int)Math.Round(w * (double)h0 / w0)).ToString(CultureInfo.InvariantCulture);
        if (!fromWidth && int.TryParse(height.Text, out var h)) width.Text = Math.Max(1, (int)Math.Round(h * (double)w0 / h0)).ToString(CultureInfo.InvariantCulture);
        syncing = false;
    }

    protected override async Task<IReadOnlyList<string>> RunAsync(CancellationToken cancellation)
    {
        if (!int.TryParse(width.Text, out var w) || !int.TryParse(height.Text, out var h)) throw new InvalidOperationException("Enter whole numbers for width and height.");
        return [await ImageTools.ResizeAsync(File, w, h, cancellation)];
    }
}

/// <summary>Add a background colour behind transparent areas.</summary>
internal sealed class BackgroundPanel(ClassifiedFile file) : ToolPanel("Add Background", "", [file], "Save", 760, 560)
{
    private MagickImage? original;
    private readonly PreviewBox preview = new(Brushes.Transparent);
    private readonly TextBox hex = NumberBox("background.color", 110);
    private MagickColor color = MagickColors.White;

    protected override string DoneTitle => "Background added";

    protected override FrameworkElement BuildBody()
    {
        original = PreviewCopy(File.Path, 900);
        preview.Background = Checkerboard();
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var c in new[] { "#FFFFFF", "#000000", "#F2F2F2", "#FF9500", "#0A84FF", "#34C759", "#FF3B30" })
        {
            var swatch = new Button { Width = 30, Height = 30, Margin = new Thickness(0, 0, 8, 0), Background = (Brush)new BrushConverter().ConvertFromString(c)!, ToolTip = c };
            swatch.Click += (_, _) => { hex.Text = c; };
            swatches.Children.Add(swatch);
        }
        swatches.Children.Add(Label("Hex"));
        swatches.Children.Add(hex);
        hex.TextChanged += (_, _) => Apply();
        hex.Text = "#FFFFFF";
        Footnote = original.HasAlpha ? "Transparent areas get the colour. The original is not changed." : "This picture has no transparent areas — the result will look the same.";
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(preview);
        Grid.SetRow(swatches, 1);
        grid.Children.Add(swatches);
        return grid;
    }

    private void Apply()
    {
        if (original is null) return;
        try
        {
            color = new MagickColor(hex.Text.Trim());
            ShowError(null);
        }
        catch (Exception)
        {
            ShowError("Enter a colour like #FF9500.");
            CanRun = false;
            return;
        }
        using var copy = (MagickImage)original.Clone();
        copy.BackgroundColor = color;
        copy.Alpha(AlphaAction.Remove);
        preview.Image.Source = ToBitmap(copy);
        CanRun = true;
    }

    protected override async Task<IReadOnlyList<string>> RunAsync(CancellationToken cancellation) =>
        [await ImageTools.BackgroundAsync(File, color, cancellation)];

    protected override void OnClosed(EventArgs e) { original?.Dispose(); base.OnClosed(e); }
}
