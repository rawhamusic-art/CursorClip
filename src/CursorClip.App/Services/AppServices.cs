using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using CursorClip.Core.Services;
using CursorClip.Platform.Capture;
using CursorClip.Platform.Clipboard;
using CursorClip.Platform.Files;
using CursorClip.Platform.Imaging;
using CursorClip.Platform.Input;
using CursorClip.Platform.Network;
using CursorClip.Platform.Ocr;
using CursorClip.Platform.Placement;
using CursorClip.Platform.Startup;
using CursorClip.Storage;

namespace CursorClip.App.Services;

public sealed class AppServices : IDisposable
{
    public AppDataPaths Paths { get; }
    public ISettingsStore SettingsStore { get; }
    public IHistoryRepository HistoryRepository { get; }
    public ISnippetRepository SnippetRepository { get; }
    public IBlobStore BlobStore { get; }

    public Win32ClipboardMonitor ClipboardMonitor { get; }
    public IGlobalInputService GlobalInputService { get; }
    public IPasteService PasteService { get; }
    public IWindowPlacementService WindowPlacementService { get; }
    public SwitchableOcrService SwitchableOcr { get; }
    public IOcrService OcrService => SwitchableOcr;
    public IImageProcessingService ImageProcessingService { get; }
    public IScreenCaptureService ScreenCaptureService { get; }
    public IUrlMetadataService UrlMetadataService { get; }
    public IRecentFilesService RecentFilesService { get; }
    public IAutoStartService AutoStartService { get; }

    public ColorConverterService ColorConverter { get; } = new();
    public ContentClassifier ContentClassifier { get; } = new();
    public TemplateEngine TemplateEngine { get; } = new();

    public event EventHandler<ClipboardItem>? HistoryUpdated;
    public event EventHandler<bool>? TemporaryModeChanged;

    private AppServices(
        AppDataPaths paths,
        ISettingsStore settingsStore,
        IHistoryRepository historyRepository,
        ISnippetRepository snippetRepository,
        IBlobStore blobStore,
        Win32ClipboardMonitor clipboardMonitor,
        IGlobalInputService globalInputService,
        IPasteService pasteService,
        IWindowPlacementService windowPlacementService,
        SwitchableOcrService ocrService,
        IImageProcessingService imageProcessingService,
        IScreenCaptureService screenCaptureService,
        IUrlMetadataService urlMetadataService,
        IRecentFilesService recentFilesService,
        IAutoStartService autoStartService)
    {
        Paths = paths;
        SettingsStore = settingsStore;
        HistoryRepository = historyRepository;
        SnippetRepository = snippetRepository;
        BlobStore = blobStore;
        ClipboardMonitor = clipboardMonitor;
        GlobalInputService = globalInputService;
        PasteService = pasteService;
        WindowPlacementService = windowPlacementService;
        SwitchableOcr = ocrService;
        ImageProcessingService = imageProcessingService;
        ScreenCaptureService = screenCaptureService;
        UrlMetadataService = urlMetadataService;
        RecentFilesService = recentFilesService;
        AutoStartService = autoStartService;

        SettingsStore.SettingsChanged += OnSettingsChanged;
    }

    public static string EphemeralDirectory => Path.Combine(Path.GetTempPath(), "CursorClip_Ephemeral");
    public string? SettingsRecoveryBackupPath { get; private set; }

    public static string BuildEphemeralImagePath(string extension, int? processId = null)
    {
        var ext = extension.TrimStart('.');
        var pid = processId ?? Environment.ProcessId;
        return Path.Combine(EphemeralDirectory, $"ephem_{pid}_{Guid.NewGuid():N}.{ext}");
    }

    private static readonly Regex EphemeralImageFileRegex = new(
        @"^ephem_([1-9][0-9]{0,9})_[0-9a-fA-F]{32}\.(png|jpe?g|webp|bmp|gif)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static int CleanupOrphanedEphemeralImages(string? directory = null, Func<int, bool>? isCursorClipPidAlive = null)
    {
        var dir = directory ?? EphemeralDirectory;
        if (!Directory.Exists(dir)) return 0;

        var checkAlive = isCursorClipPidAlive ?? IsCursorClipProcessAlive;
        var deleted = 0;
        foreach (var file in Directory.EnumerateFiles(dir, "ephem_*"))
        {
            var name = Path.GetFileName(file);
            var match = EphemeralImageFileRegex.Match(name);
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out var pid) || pid <= 0)
                continue;
            if (pid == Environment.ProcessId || checkAlive(pid))
                continue;

            try
            {
                File.Delete(file);
                deleted++;
            }
            catch { /* Best-effort orphan cleanup */ }
        }
        return deleted;
    }

    private static bool IsCursorClipProcessAlive(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited
                && proc.ProcessName.Contains("CursorClip", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false; // No running process with this PID.
        }
        catch (InvalidOperationException)
        {
            return false; // Process exited while inspecting.
        }
        catch
        {
            return true; // Fail safe: do not delete if process state cannot be verified.
        }
    }

    public static async Task<AppServices> CreateAndInitializeAsync(string? rootDir = null, CancellationToken ct = default)
    {
        CleanupOrphanedEphemeralImages();

        var paths = new AppDataPaths(rootDir);
        Directory.CreateDirectory(paths.RootDir);

        var settingsStore = new JsonSettingsStore(paths.SettingsPath);
        var settings = await settingsStore.LoadAsync(ct).ConfigureAwait(false);

        var keyManager = new DatabaseKeyManager(paths.KeyFilePath, new DpapiKeyProtector(), paths.DatabasePath);
        var dbKeyHex = await keyManager.GetOrCreateKeyHexAsync(ct).ConfigureAwait(false);

        var imageProcessor = new SkiaImageProcessingService();
        var blobStore = new LocalBlobStore(paths.BlobsDir, paths.FaviconsDir, bytes => imageProcessor.CreateThumbnail(bytes, 180));

        var historyRepo = new SqliteHistoryRepository(paths.DatabasePath, dbKeyHex);
        await historyRepo.InitializeAsync(ct).ConfigureAwait(false);

        var snippetRepo = new SqliteSnippetRepository(paths.DatabasePath, dbKeyHex);
        await snippetRepo.InitializeAsync(ct).ConfigureAwait(false);

        var clipboardMonitor = new Win32ClipboardMonitor();
        clipboardMonitor.UpdateExcludedProcesses(settings.ExcludedProcessNames);

        var focusAnchorService = new UiaFocusAnchorService();
        var pasteService = new Win32PasteService(clipboardMonitor, focusAnchorService);
        var globalInput = new Win32GlobalInputService();
        var placement = new Win32WindowPlacementService();
        var ocr = new SwitchableOcrService(paths.OcrModelsDir, settings.OcrEngine);
        var capture = new Win32ScreenCaptureService();
        var urlMeta = new HttpUrlMetadataService();
        var recentFiles = new WatcherRecentFilesService();
        recentFiles.ConfigureFolders(settings.WatchedFolders);
        var autoStart = new WindowsAutoStartService();

        var services = new AppServices(
            paths,
            settingsStore,
            historyRepo,
            snippetRepo,
            blobStore,
            clipboardMonitor,
            globalInput,
            pasteService,
            placement,
            ocr,
            imageProcessor,
            capture,
            urlMeta,
            recentFiles,
            autoStart);

        services.SettingsRecoveryBackupPath = settingsStore.LastRecoveryBackupPath;
        await historyRepo.PruneAsync(settings.Retention, ct).ConfigureAwait(false);
        return services;
    }

    public void SetTemporaryMode(bool enabled)
    {
        HistoryRepository.SetTemporaryMode(enabled);
        TemporaryModeChanged?.Invoke(this, enabled);
    }

    public async Task<ClipboardItem?> IngestCapturedPayloadAsync(CapturedClipboardPayload payload, CancellationToken ct = default)
    {
        string? imagePath = null;
        string? thumbnailPath = null;
        string? imageFormat = null;
        var isEphemeralFile = false;

        if (payload.ContentType == ClipboardContentType.Image && payload.ImagePngBytes is { Length: > 0 })
        {
            (imagePath, thumbnailPath, isEphemeralFile) = await SaveImageForCurrentModeAsync(payload.ImagePngBytes, "png", ct).ConfigureAwait(false);
            imageFormat = "png";
        }

        var item = ContentClassifier.CreateItemFromPayload(payload, imagePath, thumbnailPath, imageFormat);
        ClipboardItem saved;
        try
        {
            saved = await HistoryRepository.AddOrPromoteAsync(item, ct).ConfigureAwait(false);
        }
        catch
        {
            CleanupUnusedImageFiles(imagePath, thumbnailPath, keptImagePath: null);
            throw;
        }

        // If content-hash deduplication promoted an existing item, immediately delete the newly written duplicate file(s)
        // so neither temporary-mode images nor persistent blobs leak untracked duplicates on disk.
        CleanupUnusedImageFiles(imagePath, thumbnailPath, saved.ImagePath);
        HistoryUpdated?.Invoke(this, saved);

        if (!HistoryRepository.IsTemporaryModeActive && !saved.IsEphemeral)
        {
            _ = Task.Run(() => HistoryRepository.PruneAsync(SettingsStore.Current.Retention));
        }

        if (saved.ContentType == ClipboardContentType.Image &&
            SettingsStore.Current.EnableBackgroundOcr &&
            OcrService.IsSupported &&
            payload.ImagePngBytes is { Length: > 0 })
        {
            _ = RunBackgroundOcrAsync(saved.Id, payload.ImagePngBytes);
        }
        else if (saved.ContentType == ClipboardContentType.Url &&
                 !saved.IsEphemeral &&
                 !HistoryRepository.IsTemporaryModeActive &&
                 SettingsStore.Current.EnableUrlMetadataFetch &&
                 !string.IsNullOrWhiteSpace(saved.Url))
        {
            _ = RunBackgroundUrlMetadataAsync(saved.Id, saved.Url);
        }

        return saved;
    }

    public async Task<ClipboardItem> AddDirectTextItemAsync(string text, string sourceApp = "CursorClip", CancellationToken ct = default)
    {
        var payload = new CapturedClipboardPayload
        {
            ContentType = ClipboardContentType.Text,
            TextContent = text,
            SourceApp = sourceApp,
            CapturedAtUtc = DateTimeOffset.UtcNow
        };
        var item = ContentClassifier.CreateItemFromPayload(payload);
        var saved = await HistoryRepository.AddOrPromoteAsync(item, ct).ConfigureAwait(false);
        HistoryUpdated?.Invoke(this, saved);
        return saved;
    }

    public async Task<ClipboardItem> AddDirectImageItemAsync(byte[] imageBytes, int width, int height, ImageExportFormat format, string sourceApp = "CursorClip", CancellationToken ct = default)
    {
        var ext = format switch
        {
            ImageExportFormat.Jpeg => "jpg",
            ImageExportFormat.Webp => "webp",
            _ => "png"
        };
        var (imagePath, thumbPath, _) = await SaveImageForCurrentModeAsync(imageBytes, ext, ct).ConfigureAwait(false);
        var payload = new CapturedClipboardPayload
        {
            ContentType = ClipboardContentType.Image,
            ImagePngBytes = imageBytes,
            ImageWidth = width,
            ImageHeight = height,
            SourceApp = sourceApp,
            CapturedAtUtc = DateTimeOffset.UtcNow
        };
        var item = ContentClassifier.CreateItemFromPayload(payload, imagePath, thumbPath, ext);
        ClipboardItem saved;
        try
        {
            saved = await HistoryRepository.AddOrPromoteAsync(item, ct).ConfigureAwait(false);
        }
        catch
        {
            CleanupUnusedImageFiles(imagePath, thumbPath, keptImagePath: null);
            throw;
        }
        CleanupUnusedImageFiles(imagePath, thumbPath, saved.ImagePath);
        HistoryUpdated?.Invoke(this, saved);

        if (SettingsStore.Current.EnableBackgroundOcr && OcrService.IsSupported)
        {
            _ = RunBackgroundOcrAsync(saved.Id, imageBytes);
        }
        return saved;
    }

    private async Task<(string ImagePath, string ThumbnailPath, bool IsEphemeralFile)> SaveImageForCurrentModeAsync(
        byte[] imageBytes, string ext, CancellationToken ct)
    {
        if (!HistoryRepository.IsTemporaryModeActive)
        {
            var (savedImage, savedThumb) = await BlobStore.SaveImageAsync(imageBytes, ext, ct).ConfigureAwait(false);
            return (savedImage, savedThumb, false);
        }

        Directory.CreateDirectory(EphemeralDirectory);
        var tempPath = BuildEphemeralImagePath(ext);
        try
        {
            await File.WriteAllBytesAsync(tempPath, imageBytes, ct).ConfigureAwait(false);
            return (tempPath, tempPath, true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private static void CleanupUnusedImageFiles(string? createdImagePath, string? createdThumbPath, string? keptImagePath)
    {
        if (string.IsNullOrWhiteSpace(createdImagePath)) return;
        if (!string.IsNullOrWhiteSpace(keptImagePath)
            && string.Equals(createdImagePath, keptImagePath, StringComparison.OrdinalIgnoreCase))
            return;

        TryDeleteFile(createdImagePath);
        if (!string.IsNullOrWhiteSpace(createdThumbPath)
            && !string.Equals(createdThumbPath, createdImagePath, StringComparison.OrdinalIgnoreCase))
        {
            TryDeleteFile(createdThumbPath);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { /* Best-effort cleanup */ }
    }

    private async Task RunBackgroundOcrAsync(string itemId, byte[] imageBytes)
    {
        try
        {
            var result = await OcrService.RecognizeAsync(imageBytes).ConfigureAwait(false);
            if (result.Succeeded && !string.IsNullOrWhiteSpace(result.Text))
            {
                await HistoryRepository.UpdateOcrTextAsync(itemId, result.Text).ConfigureAwait(false);
                var updated = await HistoryRepository.GetByIdAsync(itemId).ConfigureAwait(false);
                if (updated != null) HistoryUpdated?.Invoke(this, updated);
            }
        }
        catch { /* Background enrichment must never crash app */ }
    }

    private async Task RunBackgroundUrlMetadataAsync(string itemId, string url)
    {
        try
        {
            var meta = await UrlMetadataService.FetchAsync(url).ConfigureAwait(false);
            if (meta == null) return;

            string? faviconPath = null;
            if (meta.FaviconBytes is { Length: > 0 })
            {
                var ext = string.IsNullOrWhiteSpace(meta.FaviconExtension) ? "ico" : meta.FaviconExtension;
                try
                {
                    faviconPath = await BlobStore.SaveFaviconAsync(url, meta.FaviconBytes, ext).ConfigureAwait(false);
                }
                catch { /* Ignore unsupported favicon format */ }
            }

            await HistoryRepository.UpdateUrlMetadataAsync(itemId, meta.Title, meta.Description, faviconPath).ConfigureAwait(false);
            var updated = await HistoryRepository.GetByIdAsync(itemId).ConfigureAwait(false);
            if (updated != null) HistoryUpdated?.Invoke(this, updated);
        }
        catch { /* Background enrichment must never crash app */ }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        ClipboardMonitor.UpdateExcludedProcesses(settings.ExcludedProcessNames);
        GlobalInputService.UpdateSettings(settings);
        RecentFilesService.ConfigureFolders(settings.WatchedFolders);
        SwitchableOcr.ActiveEngine = settings.OcrEngine;
        try
        {
            AutoStartService.SetEnabled(settings.LaunchAtWindowsStartup);
        }
        catch { /* Registry access errors shouldn't block settings save */ }
    }

    public void Dispose()
    {
        SettingsStore.SettingsChanged -= OnSettingsChanged;
        GlobalInputService.Dispose();
        ClipboardMonitor.Dispose();
        RecentFilesService.Dispose();
        SwitchableOcr.Dispose();
        HistoryRepository.Dispose();
        SnippetRepository.Dispose();
    }
}
