using System.IO;
using System.Windows.Media.Imaging;
using CursorClip.Core.Models;

namespace CursorClip.App.ViewModels;

public sealed class HistoryItemViewModel(ClipboardItem model)
{
    public ClipboardItem Model { get; } = model;
    public string Id => Model.Id;
    public ClipboardContentType ContentType => Model.ContentType;
    public bool IsPinned => Model.IsPinned;
    public bool IsImage => ContentType == ClipboardContentType.Image;
    public bool IsColor => ContentType == ClipboardContentType.Color;
    public bool IsUrl => ContentType == ClipboardContentType.Url;
    public bool IsFiles => ContentType == ClipboardContentType.Files;
    public string? ColorHex => Model.ColorHex;
    public string? ThumbnailPath => Model.ThumbnailPath ?? Model.ImagePath;
    public string? FaviconPath => Model.UrlFaviconPath;
    public string? Url => Model.Url;
    public string? UrlDescription => Model.UrlDescription;
    public string OcrText => Model.OcrText;
    public bool HasOcrText => !string.IsNullOrWhiteSpace(OcrText);
    public string SourceAppLabel => Model.SourceApp ?? "";
    public string CharCountText => Model.CharCount > 0 ? $"{Model.CharCount:N0} 字" : "";
    public string FullPreviewText => IsFiles ? string.Join(Environment.NewLine, Model.FilePaths) : Model.TextContent;
    public string DisplayTitle => ContentType switch
    {
        ClipboardContentType.Files => $"{Model.FilePaths.Count} 件  {string.Join("、", Model.FilePaths.Select(Path.GetFileName))}",
        ClipboardContentType.Image => $"{Model.ImageWidth} × {Model.ImageHeight}",
        ClipboardContentType.Url => Model.UrlTitle ?? Url ?? Model.PreviewText,
        _ => Model.PreviewText.Length > 0 ? Model.PreviewText : Model.TextContent
    };
    public string Subtitle => IsUrl ? UrlDescription ?? Url ?? "" : IsImage ? OcrText : "";
    public string TypeBadgeText => ContentType switch
    {
        ClipboardContentType.Image => "IMG",
        ClipboardContentType.Url => "URL",
        ClipboardContentType.Color => "色",
        ClipboardContentType.Files => "FILE",
        _ => "TXT"
    };
    public string TypeBadgeColor => ContentType switch
    {
        ClipboardContentType.Image => "#C4B5FD",
        ClipboardContentType.Url => "#38BDF8",
        ClipboardContentType.Color => "#FDA4AF",
        ClipboardContentType.Files => "#FBBF24",
        _ => "#34D399"
    };
    public string RelativeTimeText
    {
        get
        {
            var age = DateTimeOffset.UtcNow - Model.LastUsedAtUtc;
            if (age.TotalMinutes < 1) return "今";
            if (age.TotalHours < 1) return $"{age.Minutes}分前";
            return age.TotalDays < 1 ? $"{age.Hours}時間前" : $"{age.Days}日前";
        }
    }

    public BitmapImage? Icon => LoadBitmap(IsImage ? ThumbnailPath : FaviconPath, 80);
    public BitmapImage? Preview => LoadBitmap(Model.ImagePath);

    public static BitmapImage? LoadBitmap(string? path, int width = 0)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = width;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or FormatException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
