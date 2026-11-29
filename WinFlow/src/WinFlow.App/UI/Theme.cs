using System.Windows.Media;
using Microsoft.Win32;

namespace WinFlow.App.UI;

/// <summary>Colours of WinFlow's radial menu and panels (light and dark).</summary>
internal static class Theme
{
    /// <summary>MacFlow's orange accent (systemOrange) by default; changeable in Settings.</summary>
    public static Color Accent { get; private set; } = Color.FromRgb(0xFF, 0x95, 0x00);

    public static void SetAccent(string hex)
    {
        try { Accent = (Color)ColorConverter.ConvertFromString(hex); }
        catch (FormatException) { Accent = Color.FromRgb(0xFF, 0x95, 0x00); }
    }

    /// <summary>Light/Dark override from Settings; System follows Windows.</summary>
    public static WinFlow.Core.Settings.ThemeChoice Override { get; set; }

    public static bool IsDark
    {
        get
        {
            if (Override == WinFlow.Core.Settings.ThemeChoice.Dark) return true;
            if (Override == WinFlow.Core.Settings.ThemeChoice.Light) return false;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
    }

    public static Color SegmentFill => IsDark ? Color.FromArgb(0xE6, 0x2C, 0x2C, 0x2E) : Color.FromArgb(0xEB, 0xFB, 0xFB, 0xFC);
    public static Color SegmentStroke => IsDark ? Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1F, 0x00, 0x00, 0x00);
    public static Color Text => IsDark ? Color.FromRgb(0xF5, 0xF5, 0xF7) : Color.FromRgb(0x1D, 0x1D, 0x1F);
    public static Color SecondaryText => IsDark ? Color.FromArgb(0xA6, 0xF5, 0xF5, 0xF7) : Color.FromArgb(0x99, 0x1D, 0x1D, 0x1F);

    public static readonly FontFamily UiFont = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>Spring easing close to MacFlow's spring(response 0.3, damping 0.78).</summary>
internal sealed class SpringEase : System.Windows.Media.Animation.EasingFunctionBase
{
    public double Damping { get; set; } = 0.78;
    public double Frequency { get; set; } = 1.6;   // oscillations over the duration

    protected override double EaseInCore(double t)
    {
        var omega = 2 * Math.PI * Frequency;
        var zeta = Damping;
        var decay = Math.Exp(-zeta * omega * t);
        var omegaD = omega * Math.Sqrt(1 - zeta * zeta);
        return 1 - decay * (Math.Cos(omegaD * t) + zeta * omega / omegaD * Math.Sin(omegaD * t));
    }

    protected override System.Windows.Freezable CreateInstanceCore() => new SpringEase();
}
