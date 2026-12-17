namespace CursorClip.Core.Models;

public sealed record ClipboardItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public ClipboardContentType ContentType { get; init; } = ClipboardContentType.Text;
    public string TextContent { get; init; } = string.Empty;
    public string PreviewText { get; init; } = string.Empty;
    public string OcrText { get; init; } = string.Empty;
    public int CharCount { get; init; }
    public string ContentHash { get; init; } = string.Empty;

    public string? ImagePath { get; init; }
    public string? ThumbnailPath { get; init; }
    public int? ImageWidth { get; init; }
    public int? ImageHeight { get; init; }
    public string? ImageFormat { get; init; }

    public string? ColorHex { get; init; }

    public string? Url { get; init; }
    public string? UrlTitle { get; init; }
    public string? UrlDescription { get; init; }
    public string? UrlFaviconPath { get; init; }

    public IReadOnlyList<string> FilePaths { get; init; } = Array.Empty<string>();

    public string? SourceApp { get; init; }
    public string? SourceWindowTitle { get; init; }

    public bool IsPinned { get; init; }
    public bool IsEphemeral { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastUsedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public int UseCount { get; init; } = 1;
}
