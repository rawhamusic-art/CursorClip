using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using SkiaSharp;

namespace CursorClip.Platform.Imaging;

public sealed class SkiaImageProcessingService : IImageProcessingService
{
    public (int Width, int Height) GetImageDimensions(byte[] imageBytes)
    {
        using var stream = new MemoryStream(imageBytes);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("Unknown image format.");
        return (codec.Info.Width, codec.Info.Height);
    }

    public byte[] CreateThumbnail(byte[] sourceImageBytes, int maxDimension = 160)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);
        var (w, h) = GetImageDimensions(sourceImageBytes);
        int limit = Math.Min(maxDimension, Math.Max(w, h));
        return Process(sourceImageBytes, new() { TargetWidth = limit, TargetHeight = limit }).Bytes;
    }

    public ProcessedImageResult Process(byte[] sourceImageBytes, ImageEditRequest request)
    {
        using var source = SKBitmap.Decode(sourceImageBytes) ?? throw new InvalidDataException("Invalid image.");
        using (var canvas = new SKCanvas(source))
            foreach (var annotation in request.Annotations)
                Draw(canvas, source, annotation);

        var crop = request.CropRect ?? new PixelRect(0, 0, source.Width, source.Height);
        int x = Math.Max(0, crop.X), y = Math.Max(0, crop.Y);
        long right = Math.Min(source.Width, (long)crop.X + crop.Width);
        long bottom = Math.Min(source.Height, (long)crop.Y + crop.Height);
        if (right <= x || bottom <= y) throw new ArgumentException("Empty crop.", nameof(request));
        int w = (int)right - x, h = (int)bottom - y;
        int width = request.TargetWidth ?? w, height = request.TargetHeight ?? h;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (request.MaintainAspectRatio && (request.TargetWidth.HasValue || request.TargetHeight.HasValue))
        {
            double scale = Math.Min(request.TargetWidth.HasValue ? (double)width / w : double.PositiveInfinity,
                                    request.TargetHeight.HasValue ? (double)height / h : double.PositiveInfinity);
            width = Math.Max(1, checked((int)Math.Round(w * scale)));
            height = Math.Max(1, checked((int)Math.Round(h * scale)));
        }

        var sampling = (w == width && h == height)
            ? SKSamplingOptions.Default
            : new SKSamplingOptions(SKCubicResampler.Mitchell);
        using var result = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(result))
        using (var srcImage = SKImage.FromBitmap(source))
        using (var paint = new SKPaint { BlendMode = SKBlendMode.Src })
            canvas.DrawImage(srcImage, SKRect.Create(x, y, w, h), SKRect.Create(width, height), sampling, paint);

        var format = request.Format switch
        {
            ImageExportFormat.Png => SKEncodedImageFormat.Png,
            ImageExportFormat.Jpeg => SKEncodedImageFormat.Jpeg,
            ImageExportFormat.Webp => SKEncodedImageFormat.Webp,
            _ => throw new ArgumentOutOfRangeException(nameof(request))
        };
        using var data = result.Encode(format, Math.Clamp(request.Quality, 1, 100))
            ?? throw new InvalidDataException("Image encoding failed.");
        return new(data.ToArray(), width, height, request.Format);
    }

    private static void Draw(SKCanvas canvas, SKBitmap image, ImageAnnotation a)
    {
        float x = a.StartX, y = a.StartY, ex = a.EndX, ey = a.EndY;
        var rect = new SKRect(Math.Min(x, ex), Math.Min(y, ey), Math.Max(x, ex), Math.Max(y, ey));
        using var paint = new SKPaint { IsAntialias = true, StrokeWidth = a.StrokeWidth };
        var color = SKColor.TryParse(a.ColorHex, out var parsed) ? parsed : SKColors.Red;
        paint.Color = color;
        switch (a.Kind)
        {
            case AnnotationToolKind.Arrow:
                float angle = MathF.Atan2(ey - y, ex - x);
                float dx = MathF.Cos(angle) * a.StrokeWidth * 4, dy = MathF.Sin(angle) * a.StrokeWidth * 4;
                canvas.DrawLine(x, y, ex, ey, paint);
                using (var head = new SKPath())
                {
                    head.MoveTo(ex, ey);
                    head.LineTo(ex - dx + dy / 2, ey - dy - dx / 2);
                    head.LineTo(ex - dx - dy / 2, ey - dy + dx / 2);
                    head.Close();
                    canvas.DrawPath(head, paint);
                }
                break;
            case AnnotationToolKind.Highlight:
                paint.Color = color.WithAlpha(100);
                canvas.DrawRect(rect, paint);
                break;
            case AnnotationToolKind.Text:
                if (string.IsNullOrEmpty(a.Text)) return;
                using (var face = SKTypeface.FromFamilyName("Yu Gothic UI"))
                using (var font = new SKFont(face, a.FontSize))
                {
                    paint.Style = SKPaintStyle.Stroke;
                    paint.StrokeWidth = Math.Max(1, a.FontSize / 14);
                    paint.Color = SKColors.Black.WithAlpha(150);
                    canvas.DrawText(a.Text, x, y, SKTextAlign.Left, font, paint);
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = color;
                    canvas.DrawText(a.Text, x, y, SKTextAlign.Left, font, paint);
                }
                break;
            case AnnotationToolKind.Mosaic:
                int block = Math.Clamp(a.BlockSize, 1, Math.Max(image.Width, image.Height));
                int right = (int)Math.Min(image.Width, Math.Ceiling(rect.Right));
                int bottom = (int)Math.Min(image.Height, Math.Ceiling(rect.Bottom));
                paint.IsAntialias = false;
                paint.BlendMode = SKBlendMode.Src;
                for (int j = (int)Math.Max(0, rect.Top); j < bottom; j += block)
                for (int i = (int)Math.Max(0, rect.Left); i < right; i += block)
                {
                    paint.Color = image.GetPixel(i, j);
                    canvas.DrawRect(i, j, Math.Min(block, right - i), Math.Min(block, bottom - j), paint);
                }
                break;
            case AnnotationToolKind.Blur:
                using (var snapshot = image.Copy())
                using (var blur = SKImageFilter.CreateBlur(a.BlurSigma, a.BlurSigma))
                {
                    canvas.Save();
                    canvas.ClipRect(rect);
                    paint.ImageFilter = blur;
                    paint.Color = SKColors.White;
                    paint.BlendMode = SKBlendMode.Src;
                    canvas.DrawBitmap(snapshot, 0, 0, paint);
                    canvas.Restore();
                }
                break;
            case AnnotationToolKind.Pen:
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeCap = SKStrokeCap.Round;
                paint.StrokeJoin = SKStrokeJoin.Round;
                paint.StrokeWidth = Math.Max(1.5f, a.StrokeWidth);
                var pts = a.Points;
                if (pts is { Count: >= 2 })
                {
                    using var path = new SKPath();
                    path.MoveTo(pts[0].X, pts[0].Y);
                    for (var i = 1; i < pts.Count - 1; i++)
                    {
                        var midX = (pts[i].X + pts[i + 1].X) * 0.5f;
                        var midY = (pts[i].Y + pts[i + 1].Y) * 0.5f;
                        path.QuadTo(pts[i].X, pts[i].Y, midX, midY);
                    }
                    var last = pts[^1];
                    path.LineTo(last.X, last.Y);
                    canvas.DrawPath(path, paint);
                }
                else if (pts is { Count: 1 })
                {
                    paint.Style = SKPaintStyle.Fill;
                    canvas.DrawCircle(pts[0].X, pts[0].Y, paint.StrokeWidth * 0.5f, paint);
                }
                else
                {
                    canvas.DrawLine(x, y, ex, ey, paint);
                }
                break;
        }
    }
}
