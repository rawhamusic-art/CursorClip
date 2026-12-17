using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CursorClip.App.Services;
using CursorClip.Core.Models;
using Forms = System.Windows.Forms;
using Wpf = System.Windows;

namespace CursorClip.App.WebHost;

public sealed class WebHostBridge(AppServices services, LiquidGlassPanelWindow panel)
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters =
        {
            new JsonNumberEnumConverter<HotkeyModifiers>(),
            new JsonStringEnumConverter(allowIntegerValues: false)
        }
    };

    // File interchange stays compatible with the existing desktop snippet manager.
    private static readonly JsonSerializerOptions PackageJson = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };
    private static readonly JsonSerializerOptions PackageInput = new(PackageJson)
    {
        Converters = { new JsonStringEnumConverter() }
    };
    private static readonly string TemporaryDirectory = AppServices.EphemeralDirectory;
    private readonly AppDialogs dialogs = new(services);
    private readonly HashSet<string> temporaryImages = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim historyWrites = new(1, 1);
    private int historySession;

    // Capture and image saving both choose a destination before awaiting file I/O.
    // Don't change the repository's mode between selecting that path and inserting the row.
    internal async Task IngestAsync(CapturedClipboardPayload payload)
    {
        await historyWrites.WaitAsync();
        try { await Task.Run(() => services.IngestCapturedPayloadAsync(payload)); }
        finally { historyWrites.Release(); }
    }

    internal async Task SetTemporaryModeAsync(bool enabled)
    {
        await historyWrites.WaitAsync();
        try
        {
            if (enabled == services.HistoryRepository.IsTemporaryModeActive) return;
            historySession++;
            services.SetTemporaryMode(enabled);
            if (!enabled) ClearTemporaryImages();
        }
        finally { historyWrites.Release(); }
    }

    internal void ClearTemporaryImages()
    {
        // Other instances may share this directory. Only remove files from our own session.
        temporaryImages.RemoveWhere(path =>
        {
            try
            {
                File.Delete(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning("Temporary image cleanup failed: {0}", ex.GetType().Name);
                return false; // Retry on the next session cleanup or window shutdown.
            }
        });
    }

    internal void PushHistoryUpdated(ClipboardItem item)
    {
        if (item.IsEphemeral && item.ImagePath is { } path && IsTemporaryPath(path))
            temporaryImages.Add(path);
        if (item.IsEphemeral == services.HistoryRepository.IsTemporaryModeActive)
            panel.PushEvent("history:updated", new { item = ItemDto(item) });
        else if (item.IsEphemeral) ClearTemporaryImages();
    }

    public async Task<string> HandleMessageAsync(string message)
    {
        string? id = null;
        try
        {
            // WebMessageAsJson wraps postMessage(JSON.stringify(request)) in a JSON string.
            if (message.AsSpan().TrimStart().StartsWith("\""))
                message = JsonSerializer.Deserialize<string>(message)!;
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            id = Required<string>(root, "id");
            var method = Required<string>(root, "method");
            var args = root.TryGetProperty("params", out var p) ? p : JsonSerializer.SerializeToElement(new { });
            if (args.ValueKind != JsonValueKind.Object) throw new JsonException("params must be an object.");
            var result = await DispatchAsync(method, args);
            return JsonSerializer.Serialize(new { id, ok = true, result }, Json);
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { id, ok = false, error = ex.Message }, Json);
        }
    }

    private static T Required<T>(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null
            ? v.Deserialize<T>(Json) ?? throw new JsonException(name)
            : throw new JsonException($"Missing parameter: {name}");

    private static T? Optional<T>(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v.Deserialize<T>(Json) : default;

    private static string[] Strings(JsonElement p, string name)
    {
        var values = Required<string[]>(p, name);
        if (values.Length == 0 || values.Any(string.IsNullOrWhiteSpace)) throw new JsonException(name);
        return values;
    }

    private async Task<object?> DispatchAsync(string method, JsonElement p)
    {
        var history = services.HistoryRepository;
        var snippets = services.SnippetRepository;
        var paste = services.PasteService;
        var target = panel.TargetWindowHandle;
        string Id() => Required<string>(p, "id");

        switch (method)
        {
            case "history.query":
            {
                var session = historySession;
                var query = p.Deserialize<HistoryQuery>(Json)!;
                var rows = await Task.Run(async () => (await history.QueryAsync(query)).Select(ItemDto).ToArray());
                return session == historySession ? rows : Array.Empty<object>();
            }
            case "history.get":
                return await history.GetByIdAsync(Id()) is { } found ? ItemDto(found) : null;
            case "history.pin":
                return new { ok = await history.SetPinnedAsync(Id(), Required<bool>(p, "isPinned")) };
            case "history.delete":
            {
                int deleted = 0;
                foreach (var id in Strings(p, "ids"))
                    if (await history.DeleteAsync(id)) deleted++;
                return new { deleted };
            }
            case "history.updateText":
            {
                var id = Id();
                var text = Required<string>(p, "text");
                var classifier = services.ContentClassifier;
                if (!await history.UpdateTextAsync(id, text, classifier.BuildPreviewText(text), classifier.ComputeSha256Hex(text)))
                    return null;
                if (await history.GetByIdAsync(id) is not { } edited) return null;
                var item = ItemDto(edited);
                panel.PushEvent("history:updated", new { item });
                return item;
            }
            case "history.paste":
            {
                var item = await LoadItemAsync(Id());
                panel.HidePanel();
                await PasteItemAsync(item, target);
                await history.MarkUsedAsync(item.Id);
                return new { ok = true };
            }
            case "history.copyText":
            case "history.pasteText":
            {
                var text = Required<string>(p, "text");
                if (Optional<bool>(p, "saveToHistory")) await services.AddDirectTextItemAsync(text);
                if (method == "history.pasteText")
                {
                    panel.HidePanel();
                    await paste.PasteTextAsync(text, target);
                }
                else await paste.CopyTextToClipboardOnlyAsync(text);
                return new { ok = true };
            }
            case "history.pasteMultiple":
            {
                var mode = Required<MultiPasteMode>(p, "mode");
                var separator = Optional<string>(p, "separator") ?? services.SettingsStore.Current.MultiPasteSeparator;
                var items = new List<ClipboardItem>();
                foreach (var id in Strings(p, "ids")) items.Add(await LoadItemAsync(id));
                panel.HidePanel();
                await paste.PasteMultipleAsync(items, mode, separator, target);
                foreach (var item in items) await history.MarkUsedAsync(item.Id);
                return new { ok = true };
            }
            case "history.setTempMode":
                await SetTemporaryModeAsync(Required<bool>(p, "enabled"));
                return new { enabled = history.IsTemporaryModeActive };
            case "history.stats":
            {
                var stats = await history.GetStatsAsync();
                return new
                {
                    stats.TotalCount, stats.PinnedCount, stats.ImageCount, stats.DatabaseSizeBytes,
                    stats.IsTemporaryModeActive, stats.EphemeralCount, services.Paths.DatabasePath
                };
            }
            case "history.prune":
            {
                var deleted = await Task.Run(() => history.PruneAsync(services.SettingsStore.Current.Retention));
                return new { deleted, stats = await history.GetStatsAsync() };
            }
            case "image.processPreview":
            case "image.commitEdit":
            case "image.saveToFile":
                return await EditImageAsync(method, p, target);
            case "color.convert":
                return ColorDto(ParseColor(p));
            case "snippets.listFolders":
                return await snippets.GetFoldersAsync();
            case "snippets.upsertFolder":
            {
                var folder = p.Deserialize<SnippetFolder>(Json)!;
                if (string.IsNullOrWhiteSpace(folder.Name) || string.IsNullOrWhiteSpace(folder.Id))
                    throw new ArgumentException("フォルダー名と ID を確認してください。");
                var old = (await snippets.GetFoldersAsync()).FirstOrDefault(f => f.Id == folder.Id);
                if (old != null) folder = folder with
                {
                    CreatedAtUtc = old.CreatedAtUtc,
                    SortOrder = Optional<int?>(p, "sortOrder") ?? old.SortOrder
                };
                return await snippets.UpsertFolderAsync(folder);
            }
            case "snippets.deleteFolder":
                return new { ok = await snippets.DeleteFolderAsync(Id()) };
            case "snippets.list":
                return (await snippets.GetSnippetsAsync(Optional<string>(p, "folderId"), Optional<string>(p, "searchText")))
                    .Select(SnippetDto).ToArray();
            case "snippets.upsert":
            {
                var snippet = p.Deserialize<SnippetItem>(Json)!;
                if (string.IsNullOrWhiteSpace(snippet.Title) || string.IsNullOrWhiteSpace(snippet.Id)
                    || !p.TryGetProperty("contentType", out _) || !p.TryGetProperty("textContent", out _) || snippet.TextContent == null)
                    throw new ArgumentException("スニペットの内容を確認してください。");
                var old = await snippets.GetSnippetByIdAsync(snippet.Id);
                if (old != null) snippet = snippet with { CreatedAtUtc = old.CreatedAtUtc, SortOrder = old.SortOrder };
                return SnippetDto(await snippets.UpsertSnippetAsync(snippet));
            }
            case "snippets.delete":
                return new { ok = await snippets.DeleteSnippetAsync(Id()) };
            case "snippets.pickImage":
                return await PickImageAsync();
            case "snippets.extractPlaceholders":
                return services.TemplateEngine.ExtractPlaceholders(Required<string>(p, "template"));
            case "snippets.renderTemplate":
                return new { rendered = Render(Required<string>(p, "template"), Required<Dictionary<string, string>>(p, "values")) };
            case "snippets.paste":
            {
                var snippet = await snippets.GetSnippetByIdAsync(Id()) ?? throw new InvalidDataException("スニペットが見つかりません。");
                if (snippet.ContentType == ClipboardContentType.Image)
                {
                    var path = snippet.ImagePath ?? throw new InvalidDataException("画像がありません。");
                    var bytes = await ClipboardImageAsync(await File.ReadAllBytesAsync(path), Path.GetExtension(path));
                    panel.HidePanel();
                    await paste.PasteImageBytesAsync(bytes, target);
                }
                else
                {
                    var text = Optional<string>(p, "renderedText") ?? Render(snippet.TextContent);
                    panel.HidePanel();
                    await paste.PasteTextAsync(text, target);
                }
                return new { ok = true };
            }
            case "snippets.exportJson":
                return await ExportAsync(Optional<string>(p, "targetPath"));
            case "snippets.importJson":
                return await ImportAsync(Optional<string>(p, "sourcePath"), Optional<bool>(p, "replaceExisting"));
            case "recentFiles.list":
                return await Task.Run(() => services.RecentFilesService.GetRecentFiles(
                    Optional<int?>(p, "maxCount") ?? 50, Optional<string>(p, "searchFilter")));
            case "recentFiles.paste":
            {
                var paths = Strings(p, "fullPaths");
                panel.HidePanel();
                await paste.PasteFilesAsync(paths, target);
                return new { ok = true };
            }
            case "recentFiles.startDrag":
            {
                var data = new Wpf.DataObject(Wpf.DataFormats.FileDrop, Strings(p, "fullPaths"));
                var effect = await ModalAsync(() => Wpf.DragDrop.DoDragDrop(panel, data, Wpf.DragDropEffects.Copy));
                return new { ok = effect != Wpf.DragDropEffects.None };
            }
            case "overlay.screenOcr":
                return await ScreenOcrAsync() is { } ocr
                    ? new { ocr.Text, item = ocr.Item == null ? null : ItemDto(ocr.Item) } : null;
            case "overlay.eyedropper":
                return await EyedropperAsync() is { } color ? ColorDto(color) : null;
            case "ocr.status":
                return services.SwitchableOcr.GetStatus();
            case "ocr.prepareOnnx":
                return await services.SwitchableOcr.PrepareOnnxModelsAsync();
            case "settings.get":
                return services.SettingsStore.Current with { LaunchAtWindowsStartup = services.AutoStartService.IsEnabled() };
            case "settings.save":
                return await SaveSettingsAsync(p);
            case "settings.pickFolder":
                return new { path = await ModalAsync(() =>
                {
                    using var picker = new Forms.FolderBrowserDialog
                    {
                        Description = Optional<string>(p, "title") ?? "フォルダーを選択",
                        UseDescriptionForTitle = true
                    };
                    return picker.ShowDialog(panel) == Forms.DialogResult.OK ? picker.SelectedPath : null;
                }) };
            case "system.openUrl":
            {
                if (!Uri.TryCreate(Required<string>(p, "url"), UriKind.Absolute, out var uri)
                    || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0 || !uri.IsWellFormedOriginalString())
                    throw new ArgumentException("HTTP または HTTPS の URL を指定してください。");
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
                return new { ok = true };
            }
            case "window.resize":
                panel.ResizePanel(Required<double>(p, "width"), Required<double>(p, "height"));
                return new { ok = true };
            case "window.hide":
                panel.HidePanel();
                return new { ok = true };
            default:
                throw new NotSupportedException($"Unknown method: {method}");
        }
    }

    private async Task<ClipboardItem> LoadItemAsync(string id) =>
        Normalize(await services.HistoryRepository.GetByIdAsync(id)
            ?? throw new InvalidDataException("履歴が見つかりません。"));

    // UpdateTextAsync changes the text but leaves the original URL/color columns intact.
    private ClipboardItem Normalize(ClipboardItem item)
    {
        if (item.ContentType is ClipboardContentType.Url or ClipboardContentType.Color)
        {
            var type = services.ContentClassifier.ClassifyText(item.TextContent, out var hex, out var url);
            if (url != item.Url || hex != item.ColorHex || type != item.ContentType)
                return item with { ContentType = type, ColorHex = hex, Url = url,
                    UrlTitle = null, UrlDescription = null, UrlFaviconPath = null };
        }
        return item;
    }

    internal object ItemDto(ClipboardItem value)
    {
        var i = Normalize(value);
        var imageUrl = AssetUrl(i.ImagePath, ephemeral: i.IsEphemeral);
        return new
        {
            i.Id, i.ContentType, i.TextContent,
            previewText = i.ImageWidth is int width && i.ImageHeight is int height ? $"{width} × {height}" : i.PreviewText,
            i.OcrText, i.CharCount, i.ContentHash,
            i.ImagePath, i.ThumbnailPath, imageUrl,
            thumbnailUrl = i.ImagePath == i.ThumbnailPath ? imageUrl : AssetUrl(i.ThumbnailPath, ephemeral: i.IsEphemeral),
            i.ImageWidth, i.ImageHeight, i.ImageFormat, i.ColorHex, i.Url, i.UrlTitle, i.UrlDescription,
            urlFaviconUrl = AssetUrl(i.UrlFaviconPath, favicon: true), i.FilePaths, i.SourceApp,
            i.SourceWindowTitle, i.IsPinned, i.IsEphemeral, i.CreatedAtUtc, i.LastUsedAtUtc, i.UseCount
        };
    }

    private object SnippetDto(SnippetItem i) => new
    {
        i.Id, i.FolderId, i.Title, i.ContentType, i.TextContent, i.ImagePath, imageUrl = AssetUrl(i.ImagePath),
        i.ShortcutAlias, i.SortOrder, i.CreatedAtUtc, i.UpdatedAtUtc
    };

    private static bool IsTemporaryPath(string path) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), TemporaryDirectory, StringComparison.OrdinalIgnoreCase);

    private string? AssetUrl(string? path, bool favicon = false, bool ephemeral = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (ephemeral && IsTemporaryPath(path))
        {
            byte[] bytes;
            try
            {
                // A background history query can still be reading when the session ends.
                using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                bytes = new byte[checked((int)input.Length)];
                input.ReadExactly(bytes);
            }
            catch (FileNotFoundException) { return null; }
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                bytes = services.ImageProcessingService.Process(bytes, new ImageEditRequest()).Bytes;
            return $"data:image/png;base64,{Convert.ToBase64String(bytes)}";
        }
        var host = favicon ? "favicons" : "blobs";
        return $"https://{host}.cursorclip.local/{Uri.EscapeDataString(Path.GetFileName(path))}";
    }

    private static bool IsWebp(ClipboardItem item) =>
        item.ContentType == ClipboardContentType.Image && string.Equals(item.ImageFormat, "webp", StringComparison.OrdinalIgnoreCase);

    // Win32PasteService uses GDI+, which cannot decode WebP directly.
    private Task<byte[]> ClipboardImageAsync(byte[] bytes, string format) =>
        format.TrimStart('.').Equals("webp", StringComparison.OrdinalIgnoreCase)
            ? Task.Run(() => services.ImageProcessingService.Process(bytes, new ImageEditRequest()).Bytes)
            : Task.FromResult(bytes);

    private async Task PasteItemAsync(ClipboardItem item, nint target)
    {
        if (IsWebp(item))
        {
            var bytes = await ClipboardImageAsync(await File.ReadAllBytesAsync(item.ImagePath!), item.ImageFormat!);
            await services.PasteService.PasteImageBytesAsync(bytes, target);
        }
        else await services.PasteService.PasteItemAsync(item, target);
    }

    private async Task<object> EditImageAsync(string method, JsonElement p, nint target)
    {
        var session = historySession;
        var request = Required<ImageEditRequest>(p, "request");
        var id = Optional<string>(p, "itemId");
        var existing = id == null ? null : await LoadItemAsync(id);
        if (existing != null && existing.ContentType != ClipboardContentType.Image)
            throw new ArgumentException("画像の履歴を指定してください。");
        var paste = method == "image.commitEdit" && Required<bool>(p, "pasteImmediately");
        var result = await Task.Run(async () =>
        {
            byte[] bytes;
            if (Optional<string>(p, "sourceDataUrl") is { } data)
            {
                int comma = data.IndexOf(',');
                if (comma < 0 || !data.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)
                    || !data.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("画像のデータ URL が無効です。");
                bytes = Convert.FromBase64String(data[(comma + 1)..]);
            }
            else if (existing?.ImagePath is { } path) bytes = await File.ReadAllBytesAsync(path);
            else throw new ArgumentException("itemId または sourceDataUrl を指定してください。");
            ValidateImageSize(bytes, request);
            return services.ImageProcessingService.Process(bytes, request);
        });

        if (session != historySession)
            throw new InvalidOperationException("編集中に一時履歴モードが切り替わりました。");
        var mime = result.Format.ToString().ToLowerInvariant();
        var extension = result.Format == ImageExportFormat.Jpeg ? "jpg" : mime;
        if (method == "image.processPreview")
            return new
            {
                dataUrl = $"data:image/{mime};base64,{Convert.ToBase64String(result.Bytes)}",
                result.Width, result.Height, byteLength = result.Bytes.Length, result.Format
            };
        if (method == "image.saveToFile")
        {
            var savedPath = await PickFileAsync(new Microsoft.Win32.SaveFileDialog
            {
                FileName = $"CursorClip.{extension}", DefaultExt = "." + extension,
                Filter = $"{mime.ToUpperInvariant()} (*.{extension})|*.{extension}"
            });
            if (savedPath != null) await File.WriteAllBytesAsync(savedPath, result.Bytes);
            return new { savedPath };
        }

        var clipboard = await ClipboardImageAsync(result.Bytes, extension);
        ClipboardItem saved;
        await historyWrites.WaitAsync();
        try
        {
            if (session != historySession)
                throw new InvalidOperationException("編集中に一時履歴モードが切り替わりました。");
            saved = await SaveImageAsync(result, extension, existing, services.HistoryRepository.IsTemporaryModeActive);
        }
        finally { historyWrites.Release(); }
        if (paste)
        {
            panel.HidePanel();
            await services.PasteService.PasteImageBytesAsync(clipboard, target);
        }
        else await services.PasteService.CopyImageBytesToClipboardOnlyAsync(clipboard);
        return ItemDto(saved);
    }

    private void ValidateImageSize(byte[] bytes, ImageEditRequest request)
    {
        // Bound native bitmap allocations, including a single target dimension on a narrow crop.
        static void Check(double w, double h)
        {
            if (w <= 0 || h <= 0 || w > 65535 || h > 65535 || w * h > 64 * 1024 * 1024)
                throw new ArgumentException("画像のサイズが範囲外です。");
        }
        var (w, h) = services.ImageProcessingService.GetImageDimensions(bytes);
        Check(w, h);
        if (request.CropRect is { } c)
        {
            w = (int)Math.Clamp((long)c.X + c.Width, 0, w) - Math.Max(0, c.X);
            h = (int)Math.Clamp((long)c.Y + c.Height, 0, h) - Math.Max(0, c.Y);
            Check(w, h);
        }
        if (request.MaintainAspectRatio && (request.TargetWidth != null || request.TargetHeight != null))
        {
            double scale = Math.Min((request.TargetWidth ?? int.MaxValue) / (double)w,
                (request.TargetHeight ?? int.MaxValue) / (double)h);
            Check(w * scale, h * scale);
        }
        else Check(request.TargetWidth ?? w, request.TargetHeight ?? h);
        if (request.Annotations == null || request.Annotations.Any(a => a == null ||
            !float.IsFinite(a.StartX) || !float.IsFinite(a.StartY) || !float.IsFinite(a.EndX) || !float.IsFinite(a.EndY)
            || !float.IsFinite(a.BlurSigma) || !float.IsFinite(a.StrokeWidth) || !float.IsFinite(a.FontSize)))
            throw new ArgumentException("注釈の値が無効です。");
    }

    private async Task<ClipboardItem> SaveImageAsync(ProcessedImageResult result, string extension,
        ClipboardItem? existing, bool temporary)
    {
        if (existing == null && !temporary)
            return await services.AddDirectImageItemAsync(result.Bytes, result.Width, result.Height, result.Format);

        string image, thumb;
        if (temporary)
        {
            Directory.CreateDirectory(TemporaryDirectory);
            image = thumb = AppServices.BuildEphemeralImagePath(extension);
            try
            {
                await File.WriteAllBytesAsync(image, result.Bytes);
            }
            catch
            {
                try { if (File.Exists(image)) File.Delete(image); } catch { /* ignore */ }
                throw;
            }
        }
        else (image, thumb) = await services.BlobStore.SaveImageAsync(result.Bytes, extension);

        var history = services.HistoryRepository;
        ClipboardItem saved;
        try
        {
            if (existing == null)
            {
                var item = services.ContentClassifier.CreateItemFromPayload(new CapturedClipboardPayload
                {
                    ContentType = ClipboardContentType.Image, ImagePngBytes = result.Bytes,
                    ImageWidth = result.Width, ImageHeight = result.Height, SourceApp = "CursorClip"
                }, image, thumb, extension);
                saved = await history.AddOrPromoteAsync(item with { IsEphemeral = true });
                if (saved.ImagePath != image) File.Delete(image);
            }
            else
            {
                var hash = services.ContentClassifier.ComputeSha256Hex(result.Bytes);
                if (!await history.UpdateImageAsync(existing.Id, image, thumb, result.Width, result.Height, extension, hash))
                    throw new InvalidOperationException("画像の更新に失敗しました。");
                saved = existing with
                {
                    ImagePath = image, ThumbnailPath = thumb, ImageWidth = result.Width, ImageHeight = result.Height,
                    ImageFormat = extension, ContentHash = hash
                };
            }
        }
        catch
        {
            File.Delete(image);
            if (image != thumb) File.Delete(thumb);
            throw;
        }
        if (existing != null && saved.OcrText.Length > 0 && saved.ContentHash != existing.ContentHash)
        {
            await history.UpdateOcrTextAsync(saved.Id, "");
            saved = saved with { OcrText = "" };
        }
        PushHistoryUpdated(saved);
        return saved;
    }

    private ColorValue ParseColor(JsonElement p)
    {
        if (Optional<string>(p, "hex") is { } raw)
        {
            var hex = raw.Trim();
            if (services.ColorConverter.TryParse(hex.StartsWith('#') ? hex : "#" + hex, out var parsed)) return parsed;
            throw new ArgumentException("HEX の値を確認してください。");
        }
        byte alpha = Optional<byte?>(p, "a") ?? 255;
        if (Optional<double?>(p, "h") is { } h)
        {
            var s = Required<double>(p, "s");
            var l = Required<double>(p, "l");
            if (!double.IsFinite(h) || s is < 0 or > 1 || l is < 0 or > 1)
                throw new ArgumentException("HSL の値を確認してください。");
            return services.ColorConverter.FromHsl(h, s, l, alpha);
        }
        return new(Required<byte>(p, "r"), Required<byte>(p, "g"), Required<byte>(p, "b"), alpha);
    }

    private object ColorDto(ColorValue color)
    {
        var converter = services.ColorConverter;
        var (h, s, l) = converter.ToHsl(color);
        return new
        {
            color.R, color.G, color.B, color.A, h, s, l,
            hex = converter.Format(color, ColorFormatKind.Hex), rgb = converter.Format(color, ColorFormatKind.Rgb),
            hsl = converter.Format(color, ColorFormatKind.Hsl), oklch = converter.Format(color, ColorFormatKind.Oklch)
        };
    }

    private Task<T> ModalAsync<T>(Func<T> action) => panel.RunModalAsync(() => Task.FromResult(action()));

    private Task<string?> PickFileAsync(Microsoft.Win32.FileDialog dialog) =>
        ModalAsync(() => dialog.ShowDialog(panel) == true ? dialog.FileName : null);

    private async Task<object?> PickImageAsync()
    {
        var path = await PickFileAsync(new Microsoft.Win32.OpenFileDialog
        {
            Filter = "画像|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif"
        });
        if (path == null) return null;
        var bytes = await File.ReadAllBytesAsync(path);
        ValidateImageSize(bytes, new());
        var (imagePath, _) = await services.BlobStore.SaveImageAsync(bytes, Path.GetExtension(path));
        return new { imagePath, imageUrl = AssetUrl(imagePath) };
    }

    private string Render(string template, IReadOnlyDictionary<string, string>? values = null)
    {
        var engine = services.TemplateEngine;
        var clipboard = engine.ExtractPlaceholders(template).Any(x => x.Name.Equals("clipboard", StringComparison.OrdinalIgnoreCase))
            ? Wpf.Clipboard.GetText() : null;
        return engine.Render(template, values, currentClipboardText: clipboard);
    }

    private async Task<object> ExportAsync(string? path)
    {
        path ??= await PickFileAsync(new Microsoft.Win32.SaveFileDialog
        {
            FileName = "snippets.json", Filter = "JSON (*.json)|*.json"
        });
        if (path == null) return new { savedPath = (string?)null, count = 0 };
        var package = await services.SnippetRepository.ExportAsync();
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, JsonSerializer.SerializeToUtf8Bytes(package, PackageJson));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
        return new { savedPath = path, count = package.Snippets.Count };
    }

    private async Task<object> ImportAsync(string? path, bool replaceExisting)
    {
        path ??= await PickFileAsync(new Microsoft.Win32.OpenFileDialog { Filter = "JSON (*.json)|*.json" });
        if (path == null) return new { imported = 0 };
        using var doc = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
        var root = doc.RootElement;
        // Model defaults would otherwise turn an unrelated JSON object into an empty replacement.
        foreach (var name in new[] { "SchemaVersion", "Folders", "Snippets" })
            if (!root.EnumerateObject().Any(k => k.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("スニペット形式が無効です。");
        var package = root.Deserialize<SnippetExportPackage>(PackageInput);
        if (package is not { SchemaVersion: 1, Folders: not null, Snippets: not null }
            || package.Snippets.Any(s => s == null || !Enum.IsDefined(s.ContentType)))
            throw new InvalidDataException("対応していないスニペット形式です。");
        return new { imported = await services.SnippetRepository.ImportAsync(package, replaceExisting) };
    }

    internal async Task<(string Text, ClipboardItem? Item)?> ScreenOcrAsync()
    {
        var result = await panel.RunModalAsync(() => dialogs.RunScreenCaptureOcrAsync(), overlay: true);
        if (result == null) return null;
        var text = result.RecognizedText;
        if (string.IsNullOrWhiteSpace(text)) return (text, null);
        var item = await services.AddDirectTextItemAsync(text, "CursorClip OCR");
        await services.PasteService.CopyTextToClipboardOnlyAsync(text);
        return (text, item);
    }

    internal Task<ColorValue?> EyedropperAsync() =>
        panel.RunModalAsync(() => Task.FromResult(dialogs.RunScreenEyedropper()), overlay: true);

    private async Task<AppSettings> SaveSettingsAsync(JsonElement p)
    {
        var settings = p.Deserialize<AppSettings>(Json)!;
        var hotkey = settings.OpenPanelHotkey;
        var retention = settings.Retention;
        if (!p.TryGetProperty("openPanelHotkey", out _) || !p.TryGetProperty("retention", out _)
            || hotkey == null || hotkey.VirtualKeyCode is < 1 or > 255 || (int)hotkey.Modifiers is < 0 or > 15
            || string.IsNullOrWhiteSpace(hotkey.DisplayLabel) || settings.MultiPasteSeparator == null
            || settings.DoubleCopyWindowMs is < 1 or > 60000 || retention == null || retention.MaxItems is < 1
            || retention.MaxDays is < 1 or > 365000 || retention.ImageMaxDays is < 1 or > 365000
            || settings.ExcludedProcessNames == null || settings.ExcludedProcessNames.Any(string.IsNullOrWhiteSpace)
            || settings.WatchedFolders == null || settings.WatchedFolders.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("設定値を確認してください。");
        await services.SettingsStore.SaveAsync(settings);
        return services.SettingsStore.Current;
    }
}
