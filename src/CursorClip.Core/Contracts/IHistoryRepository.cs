using CursorClip.Core.Models;

namespace CursorClip.Core.Contracts;

public interface IHistoryRepository : IDisposable
{
    bool IsTemporaryModeActive { get; }

    Task InitializeAsync(CancellationToken ct = default);

    /// <summary>
    /// Adds a captured item or promotes an existing item with the same ContentHash.
    /// When temporary mode is active, stores only in memory (IsEphemeral = true).
    /// </summary>
    Task<ClipboardItem> AddOrPromoteAsync(ClipboardItem item, CancellationToken ct = default);

    Task<IReadOnlyList<ClipboardItem>> QueryAsync(HistoryQuery query, CancellationToken ct = default);
    Task<ClipboardItem?> GetByIdAsync(string id, CancellationToken ct = default);
    Task<ClipboardItem?> GetLatestAsync(CancellationToken ct = default);

    Task<bool> SetPinnedAsync(string id, bool isPinned, CancellationToken ct = default);
    Task<bool> UpdateTextAsync(string id, string newText, string newPreviewText, string newContentHash, CancellationToken ct = default);
    Task<bool> UpdateOcrTextAsync(string id, string ocrText, CancellationToken ct = default);
    Task<bool> UpdateUrlMetadataAsync(string id, string? title, string? description, string? faviconPath, CancellationToken ct = default);
    Task<bool> UpdateImageAsync(string id, string imagePath, string? thumbnailPath, int width, int height, string format, string contentHash, CancellationToken ct = default);
    Task<bool> MarkUsedAsync(string id, CancellationToken ct = default);
    Task<bool> DeleteAsync(string id, CancellationToken ct = default);

    Task<int> PruneAsync(RetentionPolicy policy, CancellationToken ct = default);
    Task<HistoryStats> GetStatsAsync(CancellationToken ct = default);

    /// <summary>
    /// Toggles screen-sharing temporary mode.
    /// Enabling hides persistent items and pins; disabling discards all ephemeral items.
    /// </summary>
    void SetTemporaryMode(bool enabled);
}
