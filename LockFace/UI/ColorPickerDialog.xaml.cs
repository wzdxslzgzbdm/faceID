using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Window = System.Windows.Window;

namespace LockFace;

/// <summary>
/// 轻量取色器：预设色板 + RGB 滑杆 + 十六进制输入。
/// WPF 没有内置的颜色选择对话框，这里自建一个与整体风格一致的。
/// </summary>
public partial class ColorPickerDialog : Window
{
    /// <summary>一组适合深色界面的预设色。</summary>
    private static readonly string[] Palette =
    {
        "#38BDF8", "#0EA5E9", "#2563EB", "#1D4ED8", "#6366F1", "#8B5CF6",
        "#A78BFA", "#C084FC", "#DB2777", "#EC4899", "#F43F5E", "#EF4444",
        "#F97316", "#F59E0B", "#FBBF24", "#FACC15", "#84CC16", "#22C55E",
        "#34D399", "#10B981", "#14B8A6", "#06B6D4", "#2DD4BF", "#0F766E",
        "#EAF2FF", "#DCE7F7", "#CBD5E1", "#94A3B8", "#64748B", "#475569",
        "#1E293B", "#0B1220", "#05080F", "#000000", "#FFFFFF", "#F87171",
    };

    private bool _syncing;

    public Color SelectedColor { get; private set; }

    public ColorPickerDialog(Color initial)
    {
        InitializeComponent();
        SelectedColor = initial;

        BuildPalette();
        OldBrush.Color = initial;
        SetColor(initial, updateSliders: true);
    }

    private void BuildPalette()
    {
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };

        foreach (var hex in Palette)
        {
            var color = ThemeApplier.ParseColor(hex, "#38BDF8");
            var btn = new Button
            {
                Width = 34,
                Height = 34,
                Margin = new Thickness(0, 0, 8, 8),
                ToolTip = hex,
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x41, 0x60)),
                BorderThickness = new Thickness(1),
                Template = CreateSwatchTemplate(),
            };

            var captured = color;
            btn.Click += (_, _) => SetColor(captured, updateSliders: true);
            wrap.Children.Add(btn);
        }

        SwatchPanel.Children.Add(wrap);
    }

    private static ControlTemplate CreateSwatchTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetBinding(Border.BackgroundProperty,
            new System.Windows.Data.Binding(nameof(Button.Background))
            {
                RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.TemplatedParent),
            });
        border.SetBinding(Border.BorderBrushProperty,
            new System.Windows.Data.Binding(nameof(Button.BorderBrush))
            {
                RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.TemplatedParent),
            });
        border.SetBinding(Border.BorderThicknessProperty,
            new System.Windows.Data.Binding(nameof(Button.BorderThickness))
            {
                RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.TemplatedParent),
            });

        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    private void SetColor(Color c, bool updateSliders)
    {
        _syncing = true;
        try
        {
            SelectedColor = c;
            NewBrush.Color = c;
            HexBox.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";

            if (updateSliders)
            {
                RSlider.Value = c.R;
                GSlider.Value = c.G;
                BSlider.Value = c.B;
            }

            RText.Text = c.R.ToString();
            GText.Text = c.G.ToString();
            BText.Text = c.B.ToString();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RGB_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing)
            return;

        var c = Color.FromRgb((byte)RSlider.Value, (byte)GSlider.Value, (byte)BSlider.Value);
        SetColor(c, updateSliders: false);
    }

    private void HexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing)
            return;

        var parsed = ThemeApplier.ParseColor(HexBox.Text, SelectedColor);
        SetColor(parsed, updateSliders: true);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
