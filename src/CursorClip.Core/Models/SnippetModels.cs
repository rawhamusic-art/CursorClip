namespace CursorClip.Core.Models;

public sealed record SnippetFolder
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string? ParentId { get; init; }
    public string Name { get; init; } = string.Empty;
    public int SortOrder { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record SnippetItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string? FolderId { get; init; }
    public string Title { get; init; } = string.Empty;
    public ClipboardContentType ContentType { get; init; } = ClipboardContentType.Text;
    public string TextContent { get; init; } = string.Empty;
    public string? ImagePath { get; init; }
    public string? ShortcutAlias { get; init; }
    public int SortOrder { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record TemplatePlaceholder(
    string Name,
    string? DefaultValue,
    bool IsBuiltIn);

public sealed record SnippetExportPackage
{
    public int SchemaVersion { get; init; } = 1;
    public DateTimeOffset ExportedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public IReadOnlyList<SnippetFolder> Folders { get; init; } = Array.Empty<SnippetFolder>();
    public IReadOnlyList<SnippetItem> Snippets { get; init; } = Array.Empty<SnippetItem>();
}
