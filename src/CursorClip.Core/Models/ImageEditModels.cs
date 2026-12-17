namespace CursorClip.Core.Models;

public enum ImageExportFormat
{
    Png = 0,
    Jpeg = 1,
    Webp = 2
}

public enum AnnotationToolKind
{
    Arrow = 0,
    Text = 1,
    Highlight = 2,
    Mosaic = 3,
    Blur = 4,
    Pen = 5
}

public readonly record struct AnnotationPoint(float X, float Y);

public sealed record PixelRect(int X, int Y, int Width, int Height);

public sealed record ImageAnnotation
{
    public AnnotationToolKind Kind { get; init; }
    public float StartX { get; init; }
    public float StartY { get; init; }
    public float EndX { get; init; }
    public float EndY { get; init; }
    public IReadOnlyList<AnnotationPoint>? Points { get; init; }
    public string ColorHex { get; init; } = "#EF4444";
    public float StrokeWidth { get; init; } = 4f;
    public string? Text { get; init; }
    public float FontSize { get; init; } = 22f;
    public int BlockSize { get; init; } = 12;
    public float BlurSigma { get; init; } = 8f;
}

public sealed record ImageEditRequest
{
    public PixelRect? CropRect { get; init; }
    public int? TargetWidth { get; init; }
    public int? TargetHeight { get; init; }
    public bool MaintainAspectRatio { get; init; } = true;
    public IReadOnlyList<ImageAnnotation> Annotations { get; init; } = Array.Empty<ImageAnnotation>();
    public ImageExportFormat Format { get; init; } = ImageExportFormat.Png;
    public int Quality { get; init; } = 90;
}

public sealed record ProcessedImageResult(
    byte[] Bytes,
    int Width,
    int Height,
    ImageExportFormat Format);
