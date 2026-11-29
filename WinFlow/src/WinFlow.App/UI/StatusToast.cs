using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using WinFlow.App.Interop;

namespace WinFlow.App.UI;

/// <summary>
/// Status notice at the top of the screen with the pointer (MacFlow's HUD):
/// result or error, optional "Show" that selects the new file in Explorer.
/// Never takes focus; hides itself after 4.5 s (success) or 10 s (error).
/// </summary>
internal sealed class StatusToast : Window
{
    private const double CardWidth = 400;
    private readonly DispatcherTimer hideTimer = new();
    private readonly StackPanel stack = new() { Margin = new Thickness(10) };

    public static StatusToast Shared { get; } = new();

    private StatusToast()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Title = "WinFlow";
        SizeToContent = SizeToContent.WidthAndHeight;
        Content = stack;
        SourceInitialized += (_, _) => Native.MakeNonActivating(new WindowInteropHelper(this).Handle);
        hideTimer.Tick += (_, _) => Dismiss();
    }

    public void ShowSuccess(string title, string? detail, IReadOnlyList<string> outputs) =>
        Present(true, title, detail, outputs, TimeSpan.FromSeconds(4.5));

    public void ShowFailure(string title, string? detail)
    {
        Present(false, title, detail, [], TimeSpan.FromSeconds(10));
        System.Media.SystemSounds.Hand.Play();
    }

    private void Present(bool success, string title, string? detail, IReadOnlyList<string> outputs, TimeSpan duration)
    {
        stack.Children.Clear();
        stack.Children.Add(Card(success, title, detail, outputs));
        hideTimer.Stop();
        hideTimer.Interval = duration;
        Opacity = 0;
        Show();
        UpdateLayout();
        PlaceAtTop();
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        var slide = new TranslateTransform(0, -12);
        stack.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(360)) { EasingFunction = new SpringEase { Damping = 0.82 } });
        hideTimer.Start();
    }

    private void PlaceAtTop()
    {
        Native.GetCursorPos(out var cursor);
        var monitor = Native.Monitors().FirstOrDefault(m => cursor.X >= m.Bounds.Left && cursor.X < m.Bounds.Right &&
                                                            cursor.Y >= m.Bounds.Top && cursor.Y < m.Bounds.Bottom);
        if (monitor.Bounds.Width == 0) monitor = Native.Monitors()[0];
        var w = (int)Math.Round(ActualWidth * monitor.Scale);
        var h = (int)Math.Round(ActualHeight * monitor.Scale);
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, Native.HWND_TOPMOST,
            monitor.Bounds.Left + (monitor.Bounds.Width - w) / 2, monitor.Bounds.Top + (int)(8 * monitor.Scale), w, h, Native.SWP_NOACTIVATE);
    }

    private void Dismiss()
    {
        hideTimer.Stop();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) => { if (Opacity == 0) Hide(); };
        BeginAnimation(OpacityProperty, fade);
    }

    private FrameworkElement Card(bool success, string title, string? detail, IReadOnlyList<string> outputs)
    {
        var tint = success ? Theme.Accent : Color.FromRgb(0xE8, 0x11, 0x23);
        var icon = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Theme.Brush(tint),
            Child = new TextBlock
            {
                Text = success ? "" : "", FontFamily = Theme.IconFont, FontSize = 13, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
        text.Children.Add(new TextBlock
        {
            Text = title, FontFamily = Theme.UiFont, FontSize = 13, FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Text), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!string.IsNullOrEmpty(detail))
        {
            text.Children.Add(new TextBlock
            {
                Text = detail, FontFamily = Theme.UiFont, FontSize = 11.5, Foreground = Theme.Brush(Theme.SecondaryText),
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap, MaxHeight = 32,
            });
        }
        var grid = new Grid { Width = CardWidth - 28, Height = 44 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(icon);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var existing = outputs.Where(p => System.IO.File.Exists(p) || System.IO.Directory.Exists(p)).ToList();
        if (existing.Count > 0)
        {
            var show = new Button { Content = "Show", Padding = new Thickness(12, 3, 12, 4), VerticalAlignment = VerticalAlignment.Center, Focusable = false };
            show.Click += (_, _) => { Reveal(existing[0]); Dismiss(); };
            Grid.SetColumn(show, 2);
            grid.Children.Add(show);
        }
        return new Border
        {
            Width = CardWidth,
            Padding = new Thickness(14, 12, 14, 12),
            CornerRadius = new CornerRadius(8),
            Background = Theme.Brush(Theme.IsDark ? Color.FromArgb(0xF2, 0x2B, 0x2B, 0x2D) : Color.FromArgb(0xF7, 0xFB, 0xFB, 0xFC)),
            BorderBrush = Theme.Brush(Theme.SegmentStroke),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = 0.22 },
            Child = grid,
        };
    }

    /// <summary>Opens Explorer with the file selected.</summary>
    public static void Reveal(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
}
