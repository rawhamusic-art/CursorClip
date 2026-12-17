namespace CursorClip.Core.Models;

public sealed record CapturedClipboardPayload
{
    public ClipboardContentType ContentType { get; init; }
    public string TextContent { get; init; } = string.Empty;
    public byte[]? ImagePngBytes { get; init; }
    public int? ImageWidth { get; init; }
    public int? ImageHeight { get; init; }
    public IReadOnlyList<string> FilePaths { get; init; } = Array.Empty<string>();
    public string? SourceApp { get; init; }
    public string? SourceWindowTitle { get; init; }
    public DateTimeOffset CapturedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record MonitorBounds(
    double WorkAreaLeft,
    double WorkAreaTop,
    double WorkAreaWidth,
    double WorkAreaHeight,
    double DpiScaleX,
    double DpiScaleY);

public sealed record PanelPlacementResult(
    double LeftDip,
    double TopDip,
    double DpiScale);

public sealed record UrlMetadataResult(
    string Url,
    string? Title,
    string? Description,
    byte[]? FaviconBytes,
    string? FaviconExtension);

public sealed record RecentFileEntry(
    string FullPath,
    string FileName,
    string DirectoryName,
    long SizeBytes,
    DateTimeOffset LastWriteTimeUtc,
    bool IsDirectory);

public sealed record ScreenBitmapCapture(
    byte[] PngBytes,
    int Width,
    int Height,
    int ScreenX,
    int ScreenY);

public sealed record OcrResult(
    string Text,
    string? LanguageTag,
    bool Succeeded,
    string? ErrorMessage = null);

public sealed record OcrEngineStatus(
    OcrEngineKind ActiveEngine,
    bool WindowsOcrSupported,
    bool OnnxModelsReady,
    string OnnxModelsDirectory,
    long OnnxModelsSizeBytes,
    string? LastError = null);
