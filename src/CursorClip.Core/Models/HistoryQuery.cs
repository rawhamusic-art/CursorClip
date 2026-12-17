namespace CursorClip.Core.Models;

public sealed record HistoryQuery
{
    public string? SearchText { get; init; }
    public ClipboardContentType? ContentType { get; init; }
    public int? MinChars { get; init; }
    public int? MaxChars { get; init; }
    public bool PinnedOnly { get; init; }
    public int Limit { get; init; } = 200;
    public int Offset { get; init; } = 0;
}

public sealed record HistoryStats(
    int TotalCount,
    int PinnedCount,
    int ImageCount,
    long DatabaseSizeBytes,
    bool IsTemporaryModeActive,
    int EphemeralCount);

public sealed record RetentionPolicy
{
    /// <summary>Maximum retention in days. Null means unlimited.</summary>
    public int? MaxDays { get; init; } = 30;

    /// <summary>Maximum non-pinned item count. Null means unlimited.</summary>
    public int? MaxItems { get; init; } = 1000;

    /// <summary>Separate retention in days for image items. Null falls back to MaxDays.</summary>
    public int? ImageMaxDays { get; init; } = 30;

    /// <summary>Pinned items are always exempt from age and count limits when true.</summary>
    public bool ExcludePinnedFromLimits { get; init; } = true;
}
