using CursorClip.Core.Models;

namespace CursorClip.Core.Contracts;

public interface IOcrService
{
    bool IsSupported { get; }
    Task<OcrResult> RecognizeAsync(byte[] imageBytes, CancellationToken ct = default);
    Task<OcrResult> RecognizeFileAsync(string imagePath, CancellationToken ct = default);
}

public interface IImageProcessingService
{
    ProcessedImageResult Process(byte[] sourceImageBytes, ImageEditRequest request);
    (int Width, int Height) GetImageDimensions(byte[] imageBytes);
    byte[] CreateThumbnail(byte[] sourceImageBytes, int maxDimension = 160);
}

public interface IScreenCaptureService
{
    ScreenBitmapCapture CaptureVirtualScreen();
    ScreenBitmapCapture CaptureRegion(int screenX, int screenY, int width, int height);
    ColorValue SamplePixel(int screenX, int screenY);
    PixelRect GetVirtualScreenBounds();
}

public interface IUrlMetadataService
{
    Task<UrlMetadataResult?> FetchAsync(string url, CancellationToken ct = default);
}

public interface IRecentFilesService : IDisposable
{
    event EventHandler? FilesChanged;

    void ConfigureFolders(IEnumerable<string> folders);
    IReadOnlyList<RecentFileEntry> GetRecentFiles(int maxCount = 50, string? searchFilter = null);
}

public interface IWindowPlacementService
{
    PanelPlacementResult CalculatePanelPlacement(
        double panelWidthDip,
        double panelHeightDip,
        double firstRowOffsetYDip,
        PanelPlacementMode mode);

    PanelPlacementResult ClampToMonitor(
        double anchorXPixel,
        double anchorYPixel,
        double panelWidthDip,
        double panelHeightDip,
        double firstRowOffsetYDip,
        MonitorBounds monitor);
}

public interface IAutoStartService
{
    bool IsEnabled();
    void SetEnabled(bool enabled, string? executablePath = null);
}
