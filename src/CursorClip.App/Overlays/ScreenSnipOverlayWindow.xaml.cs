using System.Windows;
using System.Windows.Input;
using CursorClip.Core.Models;
using CursorClip.Core.Contracts;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;

namespace CursorClip.App.Overlays;

internal sealed class FrozenScreen
{
    private readonly ScreenBitmapCapture capture;
    public BitmapSource Bitmap { get; }

    public FrozenScreen(Window window, IScreenCaptureService service)
    {
        capture = service.CaptureVirtualScreen();
        using var stream = new MemoryStream(capture.PngBytes);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        Bitmap = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        Bitmap.Freeze();
        window.SourceInitialized += (_, _) => Fit(window);
        window.DpiChanged += (_, _) => window.Dispatcher.InvokeAsync(() => Fit(window));
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    private void Fit(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero && !SetWindowPos(handle, new IntPtr(-1), capture.ScreenX, capture.ScreenY,
            capture.Width, capture.Height, 0x0010))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    public Point Pixels(Point p, FrameworkElement surface) => new(
        Math.Clamp(p.X / surface.ActualWidth, 0, 1) * Bitmap.PixelWidth,
        Math.Clamp(p.Y / surface.ActualHeight, 0, 1) * Bitmap.PixelHeight);

    public ScreenBitmapCapture Crop(Int32Rect rect)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new CroppedBitmap(Bitmap, rect)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return new(stream.ToArray(), rect.Width, rect.Height, capture.ScreenX + rect.X, capture.ScreenY + rect.Y);
    }
}

public partial class ScreenSnipOverlayWindow : Window
{
    private readonly FrozenScreen screen;
    private Point start;
    public ScreenBitmapCapture? CapturedRegion { get; private set; }

    public ScreenSnipOverlayWindow(IScreenCaptureService captureService)
    {
        screen = new(this, captureService);
        InitializeComponent();
        Snapshot.Source = screen.Bitmap;
        Surface.SizeChanged += (_, _) => Shade(Rect.Empty);
    }

    private void Shade(Rect selection)
    {
        var full = new RectangleGeometry(new Rect(Surface.RenderSize));
        Mask.Data = selection.IsEmpty ? full :
            new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(selection));
    }

    private void Start(object sender, MouseButtonEventArgs e)
    {
        start = screen.Pixels(e.GetPosition(Surface), Surface);
        Surface.CaptureMouse();
        Drag(sender, e);
    }

    private Int32Rect Selection(Point position)
    {
        var end = screen.Pixels(position, Surface);
        int x = (int)Math.Round(start.X), y = (int)Math.Round(start.Y);
        int u = (int)Math.Round(end.X), v = (int)Math.Round(end.Y);
        return new(Math.Min(x, u), Math.Min(y, v), Math.Abs(x - u), Math.Abs(y - v));
    }

    private void Drag(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!Surface.IsMouseCaptured) return;
        var r = Selection(e.GetPosition(Surface));
        double sx = Surface.ActualWidth / screen.Bitmap.PixelWidth;
        double sy = Surface.ActualHeight / screen.Bitmap.PixelHeight;
        var box = new Rect(r.X * sx, r.Y * sy, r.Width * sx, r.Height * sy);
        Shade(box);
        Canvas.SetLeft(Outline, box.Left);
        Canvas.SetTop(Outline, box.Top);
        Outline.Width = box.Width;
        Outline.Height = box.Height;
        Dimensions.Text = $"{r.Width} × {r.Height} px";
        Badge.Visibility = Visibility.Visible;
        Badge.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(Badge, Math.Max(0, Math.Min(box.Left, Surface.ActualWidth - Badge.DesiredSize.Width)));
        Canvas.SetTop(Badge, Math.Max(0, Math.Min(box.Bottom + 6, Surface.ActualHeight - Badge.DesiredSize.Height)));
    }

    private void Finish(object sender, MouseButtonEventArgs e)
    {
        if (!Surface.IsMouseCaptured) return;
        var rect = Selection(e.GetPosition(Surface));
        Surface.ReleaseMouseCapture();
        if (rect.Width < 4 || rect.Height < 4)
        {
            Badge.Visibility = Visibility.Collapsed;
            Outline.Width = Outline.Height = 0;
            Shade(Rect.Empty);
            return;
        }
        CapturedRegion = screen.Crop(rect);
        DialogResult = true;
    }

    private void OnKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) DialogResult = false;
    }

    private void Cancel(object sender, MouseButtonEventArgs e) => DialogResult = false;
}
