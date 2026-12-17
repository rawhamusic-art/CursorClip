using System.Collections.Frozen;

namespace CursorClip.Core.Services;

public sealed class ExclusionMatcher
{
    public string NormalizeProcessName(string? name)
    {
        var path = name?.Trim() ?? "";
        var file = path[(path.LastIndexOfAny(['/', '\\']) + 1)..].Trim();
        if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file[..^4].TrimEnd();
        return file.ToLowerInvariant();
    }

    public bool IsProcessExcluded(string? processName, IEnumerable<string> excludedProcessNames)
    {
        var target = NormalizeProcessName(processName);
        return target.Length > 0 && excludedProcessNames.Any(entry => NormalizeProcessName(entry) == target);
    }

    public IReadOnlySet<string> SensitiveClipboardFormatNames { get; } = new[]
    {
        "ExcludeClipboardContentFromMonitorProcessing",
        "CanIncludeInClipboardHistory",
        "Clipboard Viewer Ignore"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public bool IsSensitiveClipboardFormat(string? formatName) =>
        formatName != null && SensitiveClipboardFormatNames.Contains(formatName.Trim());
}
