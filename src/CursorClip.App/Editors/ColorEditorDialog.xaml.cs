using System.Windows;
using System.Windows.Input;
using CursorClip.Core.Models;
using CursorClip.App.Services;
using CursorClip.Core.Services;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace CursorClip.App.Editors;

public partial class ColorEditorDialog : Window
{
    private readonly ColorConverterService converter;
    private ColorValue color;
    private bool updating;
    public ColorEditDialogResult? Result { get; private set; }

    public ColorEditorDialog(ColorValue initialColor, ColorConverterService colorConverter)
    {
        InitializeComponent();
        converter = colorConverter;
        foreach (var slider in new[] { R, G, B })
            slider.ValueChanged += (_, _) =>
            {
                if (!updating) Refresh(new((byte)R.Value, (byte)G.Value, (byte)B.Value, color.A));
            };
        foreach (var slider in new[] { H, S, L })
            slider.ValueChanged += (_, _) =>
            {
                if (!updating) Refresh(converter.FromHsl(H.Value, S.Value / 100, L.Value / 100, color.A), keepHsl: true);
            };
        Hex.TextChanged += (_, _) =>
        {
            if (updating) return;
            if (converter.TryParse("#" + Hex.Text.Trim().TrimStart('#'), out var parsed))
                Refresh(parsed, keepHex: true);
            else Hex.BorderBrush = (System.Windows.Media.Brush)FindResource("BrushAccentDanger");
        };
        Refresh(initialColor);
    }

    private void Refresh(ColorValue value, bool keepHsl = false, bool keepHex = false)
    {
        updating = true;
        color = value;
        (R.Value, G.Value, B.Value) = (value.R, value.G, value.B);
        if (!keepHsl)
        {
            var hsl = converter.ToHsl(value);
            (H.Value, S.Value, L.Value) = (hsl.H, hsl.S * 100, hsl.L * 100);
        }
        Swatch.Background = new SolidColorBrush(Color.FromArgb(value.A, value.R, value.G, value.B));
        ValueHex.Text = converter.Format(value, ColorFormatKind.Hex);
        ValueRgb.Text = converter.Format(value, ColorFormatKind.Rgb);
        ValueHsl.Text = converter.Format(value, ColorFormatKind.Hsl);
        ValueOklch.Text = converter.Format(value, ColorFormatKind.Oklch);
        if (!keepHex) Hex.Text = ValueHex.Text;
        Hex.ClearValue(BorderBrushProperty);
        updating = false;
    }

    private static ColorFormatKind FormatOf(object sender) =>
        Enum.Parse<ColorFormatKind>((string)((FrameworkElement)sender).Tag);

    private void Copy(object sender, RoutedEventArgs e) => Accept(FormatOf(sender), false);
    private void Paste(object sender, RoutedEventArgs e) => Accept(FormatOf(sender), true);

    private void Accept(ColorFormatKind format, bool paste)
    {
        if (!converter.TryParse("#" + Hex.Text.Trim().TrimStart('#'), out _))
        {
            Hex.Focus();
            return;
        }
        Result = new(color, format, converter.Format(color, format), paste);
        DialogResult = true;
    }

    private void OnKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) DialogResult = false;
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Accept(PickRgb.IsChecked == true ? ColorFormatKind.Rgb :
            PickHsl.IsChecked == true ? ColorFormatKind.Hsl :
            PickOklch.IsChecked == true ? ColorFormatKind.Oklch : ColorFormatKind.Hex, true);
    }
}
