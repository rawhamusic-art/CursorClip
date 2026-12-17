using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CursorClip.Core.Models;

namespace CursorClip.Core.Services;

public sealed class ContentClassifier
{
    private readonly ColorConverterService colors = new();

    public string ComputeSha256Hex(string text) => ComputeSha256Hex(Encoding.UTF8.GetBytes(text));

    public string ComputeSha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public string BuildPreviewText(string text, int maxLength = 160)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        var preview = Regex.Replace(text.Trim(), @"\s+", " ");
        if (preview.Length <= maxLength) return preview;
        if (maxLength <= 3) return new string('.', maxLength);
        var end = maxLength - 3;
        if (char.IsHighSurrogate(preview[end - 1])) end--;
        return preview[..end].TrimEnd() + "...";
    }

    public ClipboardContentType ClassifyText(string text, out string? normalizedColorHex, out string? normalizedUrl)
    {
        normalizedColorHex = normalizedUrl = null;
        var value = text.Trim();
        if (!value.Any(char.IsWhiteSpace) && !value.Any(char.IsControl)
            && Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" && uri.Host.Length > 0 && uri.IsWellFormedOriginalString())
        {
            normalizedUrl = uri.AbsoluteUri;
            return ClipboardContentType.Url;
        }
        if (colors.TryParse(value, out var color))
        {
            normalizedColorHex = colors.Format(color, ColorFormatKind.Hex);
            return ClipboardContentType.Color;
        }
        return ClipboardContentType.Text;
    }

    public ClipboardItem CreateItemFromPayload(CapturedClipboardPayload payload, string? savedImagePath = null,
        string? thumbnailPath = null, string? imageFormat = null)
    {
        var text = payload.TextContent;
        var paths = payload.FilePaths.ToArray();
        var type = payload.ContentType;
        string? hex = null, url = null;
        string preview, hash;
        switch (type)
        {
            case ClipboardContentType.Files:
                var list = string.Join("\n", paths);
                preview = BuildPreviewText(list);
                hash = ComputeSha256Hex(list);
                break;
            case ClipboardContentType.Image:
                preview = payload.ImageWidth is int w && payload.ImageHeight is int h ? $"{w} × {h}" : "";
                hash = payload.ImagePngBytes is { } bytes ? ComputeSha256Hex(bytes)
                    : ComputeSha256Hex(savedImagePath ?? text);
                imageFormat ??= "png";
                break;
            default:
                type = ClassifyText(text, out hex, out url);
                preview = BuildPreviewText(text);
                hash = ComputeSha256Hex(text);
                break;
        }

        return new ClipboardItem
        {
            ContentType = type, TextContent = text, PreviewText = preview, CharCount = text.Length,
            ContentHash = hash, ColorHex = hex, Url = url, FilePaths = paths,
            ImagePath = savedImagePath, ThumbnailPath = thumbnailPath, ImageFormat = imageFormat,
            ImageWidth = payload.ImageWidth, ImageHeight = payload.ImageHeight,
            SourceApp = payload.SourceApp, SourceWindowTitle = payload.SourceWindowTitle,
            CreatedAtUtc = payload.CapturedAtUtc, LastUsedAtUtc = payload.CapturedAtUtc
        };
    }
}
