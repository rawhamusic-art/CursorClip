using CursorClip.Core.Models;

namespace CursorClip.Core.Contracts;

public interface IClipboardMonitor : IDisposable
{
    event EventHandler<CapturedClipboardPayload>? ClipboardCaptured;

    void Start(nint ownerWindowHandle);
    void Stop();
    void UpdateExcludedProcesses(IEnumerable<string> processNames);

    /// <summary>
    /// Temporarily suppresses capture during self-initiated clipboard writes.
    /// </summary>
    IDisposable BeginSelfWriteSuppression(TimeSpan? duration = null);
}

public interface IFocusAnchor : IDisposable
{
    bool TryRestoreFocus();
}

public interface IFocusAnchorService
{
    IFocusAnchor? CaptureFocusedElement(nint targetWindowHandle);
}

public interface IPasteService
{
    nint CaptureCurrentForegroundWindow();
    Task PasteItemAsync(ClipboardItem item, nint targetWindowHandle, CancellationToken ct = default);
    Task PasteTextAsync(string text, nint targetWindowHandle, CancellationToken ct = default);
    Task PasteImageBytesAsync(byte[] imageBytes, nint targetWindowHandle, CancellationToken ct = default);
    Task PasteFilesAsync(IReadOnlyList<string> filePaths, nint targetWindowHandle, CancellationToken ct = default);
    Task PasteMultipleAsync(IReadOnlyList<ClipboardItem> items, MultiPasteMode mode, string separator, nint targetWindowHandle, CancellationToken ct = default);
    Task CopyItemToClipboardOnlyAsync(ClipboardItem item, CancellationToken ct = default);
    Task CopyTextToClipboardOnlyAsync(string text, CancellationToken ct = default);
    Task CopyImageBytesToClipboardOnlyAsync(byte[] imageBytes, CancellationToken ct = default);
}
