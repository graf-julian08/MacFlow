using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinFlow.Core.Settings;
using WinFlow.Engines;
using WinFlow.Engines.Tools;
using Orientation = System.Windows.Controls.Orientation;

namespace WinFlow.App.UI;

/// <summary>WinFlow settings: General, Shortcuts, Appearance, Conversion, Engines, Privacy.</summary>
internal sealed class SettingsWindow : Window
{
    private static SettingsWindow? shared;

    public static void ShowShared()
    {
        shared ??= new SettingsWindow();
        shared.Show();
        if (shared.WindowState == WindowState.Minimized) shared.WindowState = WindowState.Normal;
        shared.Activate();
    }

    private readonly ListBox nav = new() { Width = 200, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly ContentControl page = new() { Margin = new Thickness(24, 8, 24, 8) };
    private readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };

    // Working copy of every setting.
    private readonly CheckBox launch = new() { Content = "Start WinFlow when I sign in" };
    private readonly CheckBox tray = new() { Content = "Show the WinFlow icon in the notification area" };
    private readonly CheckBox reveal = new() { Content = "Open the result in Explorer" };
    private readonly RadioButton outputNext = new() { Content = "Next to the original", GroupName = "out" };
    private readonly RadioButton outputFolder = new() { Content = "In this folder:", GroupName = "out" };
    private readonly TextBox folder = new() { Width = 320, Height = 30, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox convertKey = Keys(), toolsKey = Keys(), actionsKey = Keys();
    private readonly ComboBox theme = new() { Width = 180, ItemsSource = new[] { "System", "Light", "Dark" } };
    private readonly CheckBox animations = new() { Content = "Animations" };
    private readonly Slider speed = new() { Minimum = 0.5, Maximum = 2, Width = 220, SmallChange = 0.25, TickFrequency = 0.25, IsSnapToTickEnabled = true };
    private readonly ComboBox size = new() { Width = 180, ItemsSource = new[] { "Small", "Medium", "Large" } };
    private readonly ComboBox accent = new() { Width = 180, ItemsSource = new[] { "Orange", "Blue", "Purple", "Pink", "Green", "Graphite" } };
    private readonly Slider jpeg = Quality(), webp = Quality(), avif = Quality();
    private static readonly string[] AccentHex = ["#FF9500", "#0A84FF", "#AF52DE", "#FF2D55", "#34C759", "#8E8E93"];

    private static ComboBox Keys() => new() { Width = 140, ItemsSource = WinFlowSettings.Modifiers };
    private static Slider Quality() => new() { Minimum = 10, Maximum = 100, Width = 260, IsSnapToTickEnabled = true, TickFrequency = 1 };

    private SettingsWindow()
    {
        Title = "WinFlow Settings";
        Width = 860;
        Height = 600;
        MinWidth = 700;
        MinHeight = 480;
        FontFamily = Theme.UiFont;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/WinFlow.ico")); } catch (IOException) { }
        Closing += (_, e) => { e.Cancel = true; Hide(); };      // reopened from the tray or by starting WinFlow again
        Load(AppState.Settings);

        var sections = new (string Title, string Glyph, Func<FrameworkElement> Build)[]
        {
            ("General", "", General), ("Shortcuts", "", Shortcuts), ("Appearance", "", Appearance),
            ("Conversion", "", Conversion), ("Engines", "", Engines), ("Privacy & Permissions", "", Privacy),
        };
        foreach (var (title, glyph, build) in sections)
        {
            var item = new ListBoxItem
            {
                Height = 40,
                Tag = build,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 15, Width = 28, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = title, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center },
                    },
                },
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(item, "settings.nav." + title.Split(' ')[0].ToLowerInvariant());
            nav.Items.Add(item);
        }
        nav.SelectionChanged += (_, _) =>
        {
            if (nav.SelectedItem is ListBoxItem { Tag: Func<FrameworkElement> build })
                page.Content = new ScrollViewer { Content = build(), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        };
        nav.SelectedIndex = 0;

        var save = new Button { Content = "Save", MinWidth = 110, Height = 32, IsDefault = true, Background = Theme.Brush(Theme.Accent), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
        System.Windows.Automation.AutomationProperties.SetAutomationId(save, "settings.save");
        save.Click += (_, _) => Save();
        var reset = new Button { Content = "Reset to defaults", MinWidth = 130, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetAutomationId(reset, "settings.reset");
        reset.Click += (_, _) => { Load(new WinFlowSettings()); page.Content = null; var i = nav.SelectedIndex; nav.SelectedIndex = -1; nav.SelectedIndex = i; status.Text = "Defaults loaded — press Save to keep them."; };
        var footer = new DockPanel { Margin = new Thickness(24, 8, 24, 16) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { reset, save } };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(status);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var side = new Border { Padding = new Thickness(8, 16, 8, 8), Child = nav };
        grid.Children.Add(side);
        Grid.SetColumn(page, 1);
        grid.Children.Add(page);
        Grid.SetRow(footer, 1);
        Grid.SetColumnSpan(footer, 2);
        grid.Children.Add(footer);
        Content = grid;
    }

    private void Load(WinFlowSettings s)
    {
        launch.IsChecked = s.LaunchAtLogin;
        tray.IsChecked = s.ShowTrayIcon;
        reveal.IsChecked = s.OpenResultInExplorer;
        outputNext.IsChecked = s.OutputFolder is null;
        outputFolder.IsChecked = s.OutputFolder is not null;
        folder.Text = s.OutputFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        convertKey.SelectedItem = s.ConvertModifier;
        toolsKey.SelectedItem = s.ToolsModifier;
        actionsKey.SelectedItem = s.ActionsModifier;
        theme.SelectedIndex = (int)s.Theme;
        animations.IsChecked = s.Animations;
        speed.Value = s.AnimationSpeed;
        size.SelectedIndex = (int)s.MenuSize;
        accent.SelectedIndex = Math.Max(0, Array.IndexOf(AccentHex, s.Accent));
        jpeg.Value = s.JpegQuality;
        webp.Value = s.WebpQuality;
        avif.Value = s.AvifQuality;
    }

    private void Save()
    {
        var next = AppState.Settings with
        {
            LaunchAtLogin = launch.IsChecked == true,
            ShowTrayIcon = tray.IsChecked == true,
            OpenResultInExplorer = reveal.IsChecked == true,
            OutputFolder = outputFolder.IsChecked == true ? folder.Text.Trim() : null,
            ConvertModifier = (string)convertKey.SelectedItem,
            ToolsModifier = (string)toolsKey.SelectedItem,
            ActionsModifier = (string)actionsKey.SelectedItem,
            Theme = (ThemeChoice)theme.SelectedIndex,
            Animations = animations.IsChecked == true,
            AnimationSpeed = speed.Value,
            MenuSize = (MenuSize)size.SelectedIndex,
            Accent = AccentHex[Math.Max(0, accent.SelectedIndex)],
            JpegQuality = (int)jpeg.Value,
            WebpQuality = (int)webp.Value,
            AvifQuality = (int)avif.Value,
        };
        var problems = next.Validate().ToList();
        if (next.OutputFolder is { } f && !Directory.Exists(f)) problems.Add("The output folder does not exist.");
        if (problems.Count > 0)
        {
            status.Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
            status.Text = string.Join(" ", problems);
            return;
        }
        AppState.Update(next);
        status.Foreground = Theme.Brush(Theme.SecondaryText);
        status.Text = "Saved.";
        Diagnostics.TestLog.Write("settings-saved");
    }

    // MARK: Pages

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 12) };
    private static Border Card(params UIElement[] children)
    {
        var stack = new StackPanel();
        foreach (var c in children) { if (c is FrameworkElement fe && fe.Margin == default) fe.Margin = new Thickness(0, 4, 0, 4); stack.Children.Add(c); }
        return new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 12), Background = new SolidColorBrush(Color.FromArgb(0x10, 0x80, 0x80, 0x80)), Child = stack };
    }
    private static StackPanel Row(string label, UIElement control) => new()
    {
        Orientation = Orientation.Horizontal,
        Children = { new TextBlock { Text = label, Width = 180, VerticalAlignment = VerticalAlignment.Center }, control },
    };

    private FrameworkElement General()
    {
        if (launch.Parent is Panel p0) p0.Children.Remove(launch);
        Detach(tray, reveal, outputNext, outputFolder, folder);
        var browse = new Button { Content = "Browse…", Height = 30, Margin = new Thickness(8, 0, 0, 0) };
        browse.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Output folder", InitialDirectory = folder.Text };
            if (dialog.ShowDialog() == true) { folder.Text = dialog.FolderName; outputFolder.IsChecked = true; }
        };
        return new StackPanel
        {
            Children =
            {
                Heading("General"),
                Card(launch, tray, new TextBlock { Text = AppState.AutostartRegistered() ? "Autostart is registered for your account." : "Autostart is not registered.", Opacity = 0.6, FontSize = 12 }),
                Card(new TextBlock { Text = "Where results are saved", FontWeight = FontWeights.SemiBold }, outputNext,
                     new StackPanel { Orientation = Orientation.Horizontal, Children = { outputFolder, new Border { Width = 8 }, folder, browse } }, reveal),
                Note("Originals are never changed or overwritten. A result that already exists gets a new name: “Photo (2).jpg”."),
            },
        };
    }

    private static void Detach(params FrameworkElement[] elements)
    {
        foreach (var e in elements) if (e.Parent is Panel p) p.Children.Remove(e);
    }

    private FrameworkElement Shortcuts()
    {
        Detach(convertKey, toolsKey, actionsKey);
        System.Windows.Automation.AutomationProperties.SetAutomationId(convertKey, "settings.key.convert");
        System.Windows.Automation.AutomationProperties.SetAutomationId(toolsKey, "settings.key.tools");
        System.Windows.Automation.AutomationProperties.SetAutomationId(actionsKey, "settings.key.actions");
        return new StackPanel
        {
            Children =
            {
                Heading("Shortcuts"),
                Note("Start dragging files in Explorer, then hold a key to open a menu. Each menu needs its own key."),
                Card(Row("Convert", convertKey), Row("Tools", toolsKey), Row("Actions", actionsKey)),
                Note("Explorer uses the same keys while dragging (Shift = move, Ctrl = copy, Alt = shortcut). While a WinFlow menu is open, WinFlow takes the drop — releasing outside a segment does nothing, so Explorer never moves or copies anything by accident."),
            },
        };
    }

    private FrameworkElement Appearance()
    {
        Detach(theme, animations, speed, size, accent);
        return new StackPanel
        {
            Children =
            {
                Heading("Appearance"),
                Card(Row("Theme", theme), Row("Accent colour", accent), Row("Menu size", size)),
                Card(animations, Row("Animation speed", speed)),
            },
        };
    }

    private FrameworkElement Conversion()
    {
        Detach(jpeg, webp, avif);
        StackPanel QualityRow(string label, Slider slider)
        {
            var value = new TextBlock { Width = 40, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
            value.Text = ((int)slider.Value).ToString(CultureInfo.InvariantCulture);
            slider.ValueChanged += (_, _) => value.Text = ((int)slider.Value).ToString(CultureInfo.InvariantCulture);
            var row = Row(label, slider);
            row.Children.Add(value);
            return row;
        }
        return new StackPanel
        {
            Children =
            {
                Heading("Conversion"),
                Card(QualityRow("JPEG quality", jpeg), QualityRow("WebP quality", webp), QualityRow("AVIF quality", avif)),
                Note("Every result is checked after it is written (format, size, pages, streams or text). Conversions marked LIMITED lose something stated in the menu; BEST EFFORT conversions are reconstructions."),
            },
        };
    }

    private FrameworkElement Engines()
    {
        var catalog = Menu.MenuBuilder.Catalog;
        var stack = new StackPanel { Children = { Heading("Engines") } };
        foreach (var converter in catalog.Converters)
            stack.Children.Add(Card(new TextBlock { Text = converter.Name, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = $"{converter.Routes.Count} conversions available", Opacity = 0.7 }));
        var tools = new (string Name, string? Version, string Licence)[]
        {
            ("FFmpeg", ExternalTool.Version("ffmpeg", "-version"), "GPL-3.0 (separate program)"),
            ("7-Zip", ExternalTool.Version("7za", "i") ?? ExternalTool.Version("7z", "i"), "LGPL-2.1 (separate program)"),
            ("qpdf", ExternalTool.Version("qpdf", "--version"), "Apache-2.0 (separate program)"),
        };
        foreach (var (name, version, licence) in tools)
            stack.Children.Add(Card(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = version ?? "Not found — the features that need it are hidden.", Opacity = 0.7, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = licence, Opacity = 0.6, FontSize = 12 }));
        stack.Children.Add(Note($"PDF tools: {(PdfTools.Available ? "available" : "not available (qpdf missing)")}. Full licence list: docs/LICENSES.md in the WinFlow folder."));
        return stack;
    }

    private static FrameworkElement Privacy() => new StackPanel
    {
        Children =
        {
            Heading("Privacy & Permissions"),
            Card(new TextBlock { Text = "Everything runs on this PC", FontWeight = FontWeights.SemiBold },
                 new TextBlock { Text = "WinFlow makes no network connections and sends nothing anywhere.", TextWrapping = TextWrapping.Wrap }),
            Card(new TextBlock { Text = "No hooks, no keyboard monitoring", FontWeight = FontWeights.SemiBold },
                 new TextBlock { Text = "WinFlow learns only when the left mouse button goes down or up (Raw Input). Only while it is held does WinFlow look at Shift, Ctrl and Alt. It never sees what you type and cannot block or change any input.", TextWrapping = TextWrapping.Wrap }),
            Card(new TextBlock { Text = "Permissions", FontWeight = FontWeights.SemiBold },
                 new TextBlock { Text = "No administrator rights. Autostart is a per-user entry. Files are read and written with your normal rights; originals are never changed.", TextWrapping = TextWrapping.Wrap }),
        },
    };
}
