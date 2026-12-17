using System.Windows;
using System.Windows.Input;
using CursorClip.Core.Models;
using CursorClip.Core.Contracts;
using CursorClip.Core.Services;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;

namespace CursorClip.App.Overlays;

public partial class EyedropperOverlayWindow : Window
{
    private readonly FrozenScreen screen;
    private readonly ColorConverterService converter;
    private readonly WriteableBitmap zoom = new(11, 11, 96, 96, PixelFormats.Bgra32, null);
    private readonly byte[] pixels = new byte[11 * 11 * 4];
    public ColorValue? PickedColor { get; private set; }

    public EyedropperOverlayWindow(IScreenCaptureService captureService, ColorConverterService colorConverter)
    {
        screen = new(this, captureService);
        converter = colorConverter;
        InitializeComponent();
        Snapshot.Source = screen.Bitmap;
        Loupe.Source = zoom;
        Loaded += (_, _) => Sample(Mouse.GetPosition(Surface));
    }

    private ColorValue Sample(Point cursor)
    {
        var point = screen.Pixels(cursor, Surface);
        var bitmap = screen.Bitmap;
        int x = Math.Min((int)point.X, bitmap.PixelWidth - 1);
        int y = Math.Min((int)point.Y, bitmap.PixelHeight - 1);
        int left = Math.Max(x - 5, 0), top = Math.Max(y - 5, 0);
        var region = new Int32Rect(left, top, Math.Min(x + 6, bitmap.PixelWidth) - left,
            Math.Min(y + 6, bitmap.PixelHeight) - top);
        Array.Clear(pixels);
        bitmap.CopyPixels(region, pixels, 44, (top - y + 5) * 44 + (left - x + 5) * 4);
        zoom.WritePixels(new Int32Rect(0, 0, 11, 11), pixels, 44, 0);
        const int center = (5 * 11 + 5) * 4;
        var color = new ColorValue(pixels[center + 2], pixels[center + 1], pixels[center]);
        Swatch.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B));
        Hex.Text = converter.Format(color, ColorFormatKind.Hex);
        Rgb.Text = converter.Format(color, ColorFormatKind.Rgb);
        Oklch.Text = converter.Format(color, ColorFormatKind.Oklch);
        Card.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(Card, Position(cursor.X, Card.DesiredSize.Width, Surface.ActualWidth));
        Canvas.SetTop(Card, Position(cursor.Y, Card.DesiredSize.Height, Surface.ActualHeight));
        return color;
    }

    private static double Position(double coordinate, double size, double limit) =>
        coordinate + 18 + size <= limit ? coordinate + 18 : Math.Max(0, coordinate - size - 18);

    private void Track(object sender, System.Windows.Input.MouseEventArgs e) => Sample(e.GetPosition(Surface));

    private void Pick(object sender, MouseButtonEventArgs e)
    {
        PickedColor = Sample(e.GetPosition(Surface));
        DialogResult = true;
    }

    private void OnKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) DialogResult = false;
    }

    private void Cancel(object sender, MouseButtonEventArgs e) => DialogResult = false;
}
