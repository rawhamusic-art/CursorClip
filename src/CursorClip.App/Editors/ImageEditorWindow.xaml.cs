using System.Windows;
using System.Windows.Input;
using CursorClip.Core.Models;
using CursorClip.App.Services;
using CursorClip.Core.Contracts;
using SkiaSharp;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Point = System.Windows.Point;
using Button = System.Windows.Controls.Button;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace CursorClip.App.Editors;

public partial class ImageEditorWindow : Window
{
    private readonly byte[] bytes;
    private readonly IImageProcessingService service;
    private readonly PixelRect original;
    private PixelRect crop;
    private readonly List<ImageAnnotation> annotations = new();
    private readonly Stack<(PixelRect Crop, ImageAnnotation[] Marks)> history = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private ProcessedImageResult? output;
    private int tool;
    private string color = "#EF4444";
    private Point start;
    private bool syncing;
    public ImageEditDialogResult? Result { get; private set; }

    public ImageEditorWindow(byte[] sourceImageBytes, IImageProcessingService imageService)
    {
        bytes = sourceImageBytes;
        service = imageService;
        var (width, height) = service.GetImageDimensions(bytes);
        original = crop = new(0, 0, width, height);
        InitializeComponent();
        Original.Text = $"原画像   {width} × {height} px";
        W.TextChanged += (_, _) => Resize(true);
        H.TextChanged += (_, _) => Resize(false);
        LockRatio.Checked += (_, _) => Resize(true);
        Scale.ValueChanged += (_, _) =>
        {
            if (!syncing) SetScale(Scale.Value);
        };
        Font.ValueChanged += ShowCaption;
        Quality.ValueChanged += (_, _) => Schedule();
        Format.SelectionChanged += (_, _) => Schedule();
        timer.Tick += (_, _) => Render();
        Closed += (_, _) => timer.Stop();
        SetScale(100);
        Render();
    }

    private static int Rounded(double n) => Math.Max(1, (int)Math.Round(n));

    private void SetScale(double percent)
    {
        syncing = true;
        Scale.Value = percent;
        W.Text = Rounded(crop.Width * percent / 100).ToString();
        H.Text = Rounded(crop.Height * percent / 100).ToString();
        syncing = false;
        Schedule();
    }

    private void Resize(bool width)
    {
        if (syncing) return;
        if (int.TryParse(width ? W.Text : H.Text, out int value) && value is > 0 and <= 65535)
        {
            syncing = true;
            double ratio = (double)value / (width ? crop.Width : crop.Height);
            if (LockRatio.IsChecked == true)
            {
                if (width) H.Text = Rounded(crop.Height * ratio).ToString();
                else W.Text = Rounded(crop.Width * ratio).ToString();
            }
            Scale.Value = Math.Clamp(100 * ratio, 25, 100);
            syncing = false;
        }
        Schedule();
    }

    private void Schedule()
    {
        output = null;
        timer.Stop();
        timer.Start();
        Status.Text = "処理中…";
    }

    private void Render()
    {
        timer.Stop();
        if (!int.TryParse(W.Text, out int width) || !int.TryParse(H.Text, out int height)
            || width is < 1 or > 65535 || height is < 1 or > 65535 || (long)width * height > 100_000_000)
        {
            Status.Text = "幅・高さは 1～65535 px、合計 1 億画素以内で指定してください。";
            return;
        }
        try
        {
            // The linked fields have already applied the ratio, including pixel rounding.
            var result = service.Process(bytes, new()
            {
                CropRect = crop, TargetWidth = width, TargetHeight = height, MaintainAspectRatio = false,
                Annotations = annotations.ToArray(), Format = (ImageExportFormat)Format.SelectedIndex,
                Quality = (int)Quality.Value
            });
            using var bitmap = SKBitmap.Decode(result.Bytes,
                new SKImageInfo(result.Width, result.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            if (bitmap == null) throw new System.IO.InvalidDataException("画像を読み込めません。");
            Preview.Source = BitmapSource.Create(result.Width, result.Height, 96, 96, PixelFormats.Pbgra32,
                null, bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
            Board.Width = result.Width;
            Board.Height = result.Height;
            output = result;
            Status.Text = $"{result.Width} × {result.Height} px / {result.Bytes.Length / 1024d:N1} KB";
        }
        catch (Exception error)
        {
            Status.Text = error.Message;
        }
    }

    private void ChooseTool(object sender, RoutedEventArgs e)
    {
        tool = int.Parse((string)((FrameworkElement)sender).Tag);
        if (Prompt != null) Dismiss(sender, e);
    }

    private void ChooseColor(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        color = (string)button.Tag;
        foreach (var item in ((StackPanel)button.Parent).Children.OfType<Button>())
            item.Content = item == button ? "✓" : null;
        button.Foreground = color == "#FFFFFF" ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.White;
        ShowCaption(sender, e);
    }

    // WPF inverts the Viewbox transform before GetPosition. Board units are output pixels.
    private Point SourcePoint(System.Windows.Input.MouseEventArgs e)
    {
        var p = e.GetPosition(Board);
        return new(crop.X + Math.Clamp(p.X / Board.Width, 0, 1) * crop.Width,
                   crop.Y + Math.Clamp(p.Y / Board.Height, 0, 1) * crop.Height);
    }

    private void Start(object sender, MouseButtonEventArgs e)
    {
        if (output == null) Render();
        if (output == null) return;
        start = SourcePoint(e);
        if (tool == (int)AnnotationToolKind.Text)
        {
            Prompt.Visibility = Visibility.Visible;
            Caption.Focus();
            ShowCaption(sender, e);
        }
        else Board.CaptureMouse();
    }

    private void ClearPreview()
    {
        Marks.Children.Clear();
        Marks.Width = crop.Width;
        Marks.Height = crop.Height;
        Marks.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        Marks.VerticalAlignment = VerticalAlignment.Top;
        Marks.RenderTransform = new MatrixTransform(Board.Width / crop.Width, 0, 0, Board.Height / crop.Height,
            -crop.X * Board.Width / crop.Width, -crop.Y * Board.Height / crop.Height);
    }

    private SolidColorBrush Ink => new((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color));

    private void Drag(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!Board.IsMouseCaptured) return;
        ClearPreview();
        var end = SourcePoint(e);
        if (tool == 0)
        {
            Marks.Children.Add(new Line { X1 = start.X, Y1 = start.Y, X2 = end.X, Y2 = end.Y,
                Stroke = Ink, StrokeThickness = Stroke.Value });
            var axis = end - start;
            if (axis.Length == 0) return;
            axis.Normalize();
            axis *= Stroke.Value * 4;
            var side = new Vector(-axis.Y, axis.X) / 2;
            Marks.Children.Add(new Polygon { Points = new() { end, end - axis + side, end - axis - side }, Fill = Ink });
            return;
        }
        var rect = new Rect(start, end);
        var shape = new Rectangle { Width = rect.Width, Height = rect.Height,
            Stroke = tool == 2 ? Ink : (System.Windows.Media.Brush)FindResource("BrushAccentSky"),
            StrokeThickness = 2, Fill = new SolidColorBrush(Ink.Color) { Opacity = 0.35 } };
        Canvas.SetLeft(shape, rect.Left);
        Canvas.SetTop(shape, rect.Top);
        Marks.Children.Add(shape);
    }

    private void Remember() => history.Push((crop, annotations.ToArray()));

    private void Annotate(Point end, string? text = null)
    {
        Remember();
        annotations.Add(new()
        {
            Kind = (AnnotationToolKind)tool, StartX = (float)start.X, StartY = (float)start.Y,
            EndX = (float)end.X, EndY = (float)end.Y, Text = text, ColorHex = color,
            StrokeWidth = (float)Stroke.Value, FontSize = (float)Font.Value, BlockSize = (int)Block.Value
        });
        Schedule();
        Render();
    }

    private void Finish(object sender, MouseButtonEventArgs e)
    {
        if (!Board.IsMouseCaptured) return;
        Board.ReleaseMouseCapture();
        Marks.Children.Clear();
        var end = SourcePoint(e);
        if (start == end) return;
        if (tool != 5)
        {
            if (tool == 0 || (start.X != end.X && start.Y != end.Y)) Annotate(end);
            return;
        }
        var box = new Rect(start, end);
        int x = (int)Math.Round(box.Left), y = (int)Math.Round(box.Top);
        int w = (int)Math.Round(box.Right) - x, h = (int)Math.Round(box.Bottom) - y;
        if (w < 1 || h < 1) return;
        Remember();
        ChangeCrop(new(x, y, w, h));
    }

    private void ChangeCrop(PixelRect region)
    {
        crop = region;
        SetScale(100);
        Render();
    }

    private void ShowCaption(object sender, RoutedEventArgs e)
    {
        if (Prompt.Visibility != Visibility.Visible) return;
        ClearPreview();
        var label = new TextBlock { Text = Caption.Text, Foreground = Ink, FontSize = Font.Value };
        Canvas.SetLeft(label, start.X);
        Canvas.SetTop(label, start.Y - Font.Value);
        Marks.Children.Add(label);
    }

    private void Dismiss(object sender, RoutedEventArgs e)
    {
        Prompt.Visibility = Visibility.Collapsed;
        Caption.Clear();
        Marks.Children.Clear();
    }

    private void AddText(object sender, RoutedEventArgs e)
    {
        if (Caption.Text.Length > 0) Annotate(start, Caption.Text);
        Dismiss(sender, e);
    }

    private void Undo(object sender, RoutedEventArgs e)
    {
        if (!history.TryPop(out var state)) return;
        Dismiss(sender, e);
        annotations.Clear();
        annotations.AddRange(state.Marks);
        if (crop != state.Crop) ChangeCrop(state.Crop);
        else Schedule();
    }

    private void ClearMarks(object sender, RoutedEventArgs e)
    {
        Dismiss(sender, e);
        if (annotations.Count == 0) return;
        Remember();
        annotations.Clear();
        Schedule();
    }

    private void ResetCrop(object sender, RoutedEventArgs e)
    {
        if (crop == original) return;
        Dismiss(sender, e);
        Remember();
        ChangeCrop(original);
    }

    private ProcessedImageResult? Export()
    {
        if (Prompt.Visibility == Visibility.Visible) AddText(this, new RoutedEventArgs());
        if (output == null) Render();
        return output;
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        if (Export() is not { } result) return;
        string ext = result.Format == ImageExportFormat.Jpeg ? "jpg" : result.Format.ToString().ToLowerInvariant();
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = $"{result.Format}|*.{ext}", DefaultExt = ext };
        if (dialog.ShowDialog(this) != true) return;
        try { System.IO.File.WriteAllBytes(dialog.FileName, result.Bytes); }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            Status.Text = error.Message;
        }
    }

    private void Copy(object sender, RoutedEventArgs e) => Accept(false);
    private void Paste(object sender, RoutedEventArgs e) => Accept(true);

    private void Accept(bool paste)
    {
        if (Export() is not { } result) return;
        Result = new(result.Bytes, result.Width, result.Height, result.Format, paste);
        DialogResult = true;
    }

    private void OnKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Caption.IsKeyboardFocused && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            AddText(sender, e);
        }
        else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control &&
                 Keyboard.FocusedElement is not System.Windows.Controls.TextBox)
        {
            e.Handled = true;
            Undo(sender, e);
        }
        else if (e.Key == Key.Escape) DialogResult = false;
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Accept(true);
        }
    }
}
