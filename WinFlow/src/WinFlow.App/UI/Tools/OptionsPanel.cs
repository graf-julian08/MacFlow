using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using WinFlow.Core.Files;
using Orientation = System.Windows.Controls.Orientation;

namespace WinFlow.App.UI.Tools;

/// <summary>One input of an options popup.</summary>
internal abstract record Field(string Id, string Label);
internal sealed record SliderField(string Id, string Label, double Min, double Max, double Value, double Step, Func<double, string> Format) : Field(Id, Label);
internal sealed record ChoiceField(string Id, string Label, string[] Options, int Selected = 0) : Field(Id, Label);
internal sealed record NumberField(string Id, string Label, double Value, string Unit) : Field(Id, Label);
internal sealed record TextField(string Id, string Label, string Value = "", bool Secret = false) : Field(Id, Label);
internal sealed record InfoField(string Id, string Label, string Text) : Field(Id, Label);

/// <summary>Values the user chose, by field id.</summary>
internal sealed class FieldValues(Dictionary<string, Func<object>> readers)
{
    public double Number(string id) => Convert.ToDouble(readers[id](), CultureInfo.InvariantCulture);
    public string Text(string id) => (string)readers[id]();
    public int Choice(string id) => (int)readers[id]();
}

/// <summary>A tool popup made of declared fields — every parameter tool looks and behaves the same.</summary>
internal sealed class OptionsPanel : ToolPanel
{
    private readonly Func<IReadOnlyList<ClassifiedFile>, FieldValues, CancellationToken, Task<IReadOnlyList<string>>> run;
    private readonly Dictionary<string, Func<object>> readers = [];
    private readonly string done;

    public OptionsPanel(string tool, string glyph, IReadOnlyList<ClassifiedFile> files, string primary, string done, string note, Field[] fields,
                        Func<IReadOnlyList<ClassifiedFile>, FieldValues, CancellationToken, Task<IReadOnlyList<string>>> run)
        : base(tool, glyph, files, primary, 600, 200 + fields.Length * 56)
    {
        this.run = run;
        this.done = done;
        Footnote = note;
    }

    protected override string DoneTitle => done;

    protected override FrameworkElement BuildBody()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // BuildBody runs inside the base constructor: the fields come from a static hand-over.
        var list = Pending ?? [];
        for (var i = 0; i < list.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            var field = list[i];
            var label = Label(field.Label);
            Grid.SetRow(label, i);
            grid.Children.Add(label);
            FrameworkElement control;
            switch (field)
            {
                case SliderField s:
                {
                    var slider = SliderFor(s.Id, s.Min, s.Max, s.Value, s.Step);
                    var value = new TextBlock { Width = 70, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Text = s.Format(s.Value) };
                    slider.ValueChanged += (_, _) => value.Text = s.Format(slider.Value);
                    var dock = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(value, Dock.Right);
                    dock.Children.Add(value);
                    dock.Children.Add(slider);
                    readers[s.Id] = () => slider.Value;
                    control = dock;
                    break;
                }
                case ChoiceField c:
                {
                    var box = new ComboBox { ItemsSource = c.Options, SelectedIndex = c.Selected, Width = 220, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                    SetId(box, c.Id);
                    readers[c.Id] = () => box.SelectedIndex;
                    control = box;
                    break;
                }
                case NumberField n:
                {
                    var box = NumberBox(n.Id, 110);
                    box.Text = n.Value.ToString("0.###", CultureInfo.InvariantCulture);
                    readers[n.Id] = () => double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                        ? v : throw new FormatException($"\"{n.Label}\" needs a number.");
                    control = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { box, new TextBlock { Text = " " + n.Unit, VerticalAlignment = VerticalAlignment.Center } } };
                    break;
                }
                case TextField t when t.Secret:
                {
                    var box = new PasswordBox { Width = 260, Height = 30, HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center };
                    SetId(box, t.Id);
                    readers[t.Id] = () => box.Password;
                    control = box;
                    break;
                }
                case TextField t:
                {
                    var box = new TextBox { Text = t.Value, Width = 320, Height = 30, HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center };
                    SetId(box, t.Id);
                    readers[t.Id] = () => box.Text;
                    control = box;
                    break;
                }
                case InfoField info:
                    control = new TextBlock { Text = info.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
                    break;
                default:
                    continue;
            }
            Grid.SetRow(control, i);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }
        return grid;
    }

    [ThreadStatic] private static Field[]? Pending;

    /// <summary>Creates the panel; fields must be known while the base constructor builds the body.</summary>
    public static OptionsPanel Create(string tool, string glyph, IReadOnlyList<ClassifiedFile> files, string primary, string done, string note, Field[] fields,
                                      Func<IReadOnlyList<ClassifiedFile>, FieldValues, CancellationToken, Task<IReadOnlyList<string>>> run)
    {
        Pending = fields;
        try { return new OptionsPanel(tool, glyph, files, primary, done, note, fields, run); }
        finally { Pending = null; }
    }

    protected override Task<IReadOnlyList<string>> RunAsync(CancellationToken cancellation) => run(Files, new FieldValues(readers), cancellation);
}
