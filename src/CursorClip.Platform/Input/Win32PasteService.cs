using System.Collections.Specialized;
using System.ComponentModel;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using SkiaSharp;
using static CursorClip.Platform.Win32.NativeMethods;
using ClipboardApi = System.Windows.Forms.Clipboard;

namespace CursorClip.Platform.Input;

public sealed class Win32PasteService(
    IClipboardMonitor? clipboardMonitor = null,
    IFocusAnchorService? focusAnchorService = null) : IPasteService
{
    private readonly record struct PreparedClipboardItem(
        ClipboardContentType ContentType,
        string? Text,
        byte[]? ImageBytes,
        IReadOnlyList<string>? FilePaths);

    public nint CaptureCurrentForegroundWindow() => GetForegroundWindow();

    public Task PasteItemAsync(ClipboardItem item, nint targetWindowHandle, CancellationToken ct = default) =>
        PasteAsync(CopyItemToClipboardOnlyAsync(item, ct), targetWindowHandle, ct);

    public Task PasteTextAsync(string text, nint targetWindowHandle, CancellationToken ct = default) =>
        PasteAsync(CopyTextToClipboardOnlyAsync(text, ct), targetWindowHandle, ct);

    public Task PasteImageBytesAsync(byte[] imageBytes, nint targetWindowHandle, CancellationToken ct = default) =>
        PasteAsync(CopyImageBytesToClipboardOnlyAsync(imageBytes, ct), targetWindowHandle, ct);

    public Task PasteFilesAsync(IReadOnlyList<string> filePaths, nint targetWindowHandle, CancellationToken ct = default) =>
        PasteAsync(CopyFilesAsync(filePaths, ct), targetWindowHandle, ct);

    public async Task PasteMultipleAsync(IReadOnlyList<ClipboardItem> items, MultiPasteMode mode,
        string separator, nint targetWindowHandle, CancellationToken ct = default)
    {
        if (items.Count == 0) return;

        if (mode == MultiPasteMode.JoinWithNewLine)
        {
            var texts = items.Where(i => i.ContentType is not (ClipboardContentType.Files or ClipboardContentType.Image))
                .Select(TextOf).ToArray();
            if (texts.Length > 0) await PasteTextAsync(string.Join(separator, texts), targetWindowHandle, ct);
            return;
        }

        if (targetWindowHandle == 0) throw new ArgumentException("No paste target.", nameof(targetWindowHandle));

        // 1. Preload all image blobs & convert WebP->PNG in parallel BEFORE entering the paste loop
        // so there is zero disk I/O or re-encoding stall between items.
        var prepared = await Task.WhenAll(items.Select(item => PrepareItemAsync(item, ct))).ConfigureAwait(false);

        // 2. Establish target focus once and anchor both the Win32 child focus HWND and the UIA element
        // (which also tracks individual DOM inputs inside Chrome/Edge/Electron/Slack/Discord).
        await EnsureForegroundAndFocusAsync(targetWindowHandle, 0, null, ct).ConfigureAwait(false);
        var initialFocusHwnd = GetFocusedChildHwnd(targetWindowHandle);
        using var focusAnchor = focusAnchorService?.CaptureFocusedElement(targetWindowHandle);

        nint userSwitchedWindow = 0;

        for (var i = 0; i < prepared.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i > 0)
            {
                await Task.Delay(120, ct).ConfigureAwait(false);
            }

            CaptureUserWindowSwitch(targetWindowHandle, ref userSwitchedWindow);

            await WritePreparedToClipboardAsync(prepared[i], ct).ConfigureAwait(false);
            var sequence = GetClipboardSequenceNumber();

            CaptureUserWindowSwitch(targetWindowHandle, ref userSwitchedWindow);

            // Re-assert the original paste target & focused control/DOM element before every Ctrl+V.
            await EnsureForegroundAndFocusAsync(targetWindowHandle, initialFocusHwnd, focusAnchor, ct).ConfigureAwait(false);
            await WaitForModifiersReleasedAsync(ct).ConfigureAwait(false);

            // If focus slipped while waiting for modifiers, assert it one last time right before SendInput.
            if (GetForegroundWindow() != targetWindowHandle)
            {
                CaptureUserWindowSwitch(targetWindowHandle, ref userSwitchedWindow);
                await EnsureForegroundAndFocusAsync(targetWindowHandle, initialFocusHwnd, focusAnchor, ct).ConfigureAwait(false);
            }
            else
            {
                focusAnchor?.TryRestoreFocus();
            }

            if (GetForegroundWindow() != targetWindowHandle)
                throw new InvalidOperationException("Paste target lost focus.");
            if (sequence != GetClipboardSequenceNumber())
                throw new InvalidOperationException("Clipboard changed before paste.");

            SendCtrlV();
        }

        // 3. If the user moved to another window mid-paste, finish pasting into the original target first,
        // wait briefly for the last Ctrl+V to be consumed, then smoothly return them to their new window.
        if (userSwitchedWindow != 0 && userSwitchedWindow != targetWindowHandle && IsWindow(userSwitchedWindow))
        {
            await Task.Delay(110, ct).ConfigureAwait(false);
            ForceRestoreFocus(userSwitchedWindow, 0);
        }
    }

    private static void CaptureUserWindowSwitch(nint targetWindowHandle, ref nint userSwitchedWindow)
    {
        var fg = GetForegroundWindow();
        if (fg != 0 && fg != targetWindowHandle && IsWindow(fg))
            userSwitchedWindow = fg;
    }

    private static async Task<PreparedClipboardItem> PrepareItemAsync(ClipboardItem item, CancellationToken ct)
    {
        switch (item.ContentType)
        {
            case ClipboardContentType.Image:
            {
                var path = item.ImagePath ?? throw new InvalidDataException("Missing image path.");
                var raw = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
                var normalized = await Task.Run(() => NormalizeImageBytesForClipboard(raw), ct).ConfigureAwait(false);
                return new(ClipboardContentType.Image, null, normalized, null);
            }
            case ClipboardContentType.Files:
                return new(ClipboardContentType.Files, null, null, item.FilePaths);
            default:
                return new(item.ContentType, TextOf(item), null, null);
        }
    }

    private Task WritePreparedToClipboardAsync(PreparedClipboardItem prepared, CancellationToken ct) =>
        prepared.ContentType switch
        {
            ClipboardContentType.Image => CopyImageBytesToClipboardOnlyAsync(prepared.ImageBytes!, ct),
            ClipboardContentType.Files => CopyFilesAsync(prepared.FilePaths!, ct),
            _ => CopyTextToClipboardOnlyAsync(prepared.Text ?? string.Empty, ct)
        };

    internal static bool IsPngBytes(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 8
        && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
        && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A;

    internal static bool IsWebpBytes(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 12
        && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
        && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P';

    public static byte[] NormalizeImageBytesForClipboard(byte[] imageBytes)
    {
        if (!IsWebpBytes(imageBytes)) return imageBytes;
        using var sk = SKBitmap.Decode(imageBytes) ?? throw new InvalidDataException("Invalid WebP image.");
        using var data = sk.Encode(SKEncodedImageFormat.Png, 100) ?? throw new InvalidDataException("Failed to encode WebP as PNG.");
        return data.ToArray();
    }

    private static string TextOf(ClipboardItem item) => item.ContentType switch
    {
        ClipboardContentType.Url => item.Url ?? item.TextContent,
        ClipboardContentType.Color => item.ColorHex ?? item.TextContent,
        _ => item.TextContent
    };

    public async Task CopyItemToClipboardOnlyAsync(ClipboardItem item, CancellationToken ct = default)
    {
        switch (item.ContentType)
        {
            case ClipboardContentType.Image:
                var bytes = await File.ReadAllBytesAsync(item.ImagePath ?? throw new InvalidDataException("Missing image path."), ct);
                await CopyImageBytesToClipboardOnlyAsync(bytes, ct);
                break;
            case ClipboardContentType.Files:
                await CopyFilesAsync(item.FilePaths, ct);
                break;
            default:
                await CopyTextToClipboardOnlyAsync(TextOf(item), ct);
                break;
        }
    }

    public Task CopyTextToClipboardOnlyAsync(string text, CancellationToken ct = default) =>
        WriteAsync(() => ClipboardApi.SetText(text), ct);

    private Task CopyFilesAsync(IReadOnlyList<string> paths, CancellationToken ct) => WriteAsync(() =>
    {
        var files = new StringCollection();
        files.AddRange(paths.ToArray());
        ClipboardApi.SetFileDropList(files);
    }, ct);

    public Task CopyImageBytesToClipboardOnlyAsync(byte[] imageBytes, CancellationToken ct = default)
    {
        var normalized = NormalizeImageBytesForClipboard(imageBytes);
        var alreadyPng = IsPngBytes(normalized);
        return WriteAsync(() =>
        {
            using var input = new MemoryStream(normalized, writable: false);
            using var bitmap = new Bitmap(input);
            var data = new DataObject();
            data.SetImage(bitmap);
            if (alreadyPng)
            {
                // Avoid expensive GDI+ PNG re-encoding (200-500ms/image) when bytes are already PNG.
                using var png = new MemoryStream(normalized, writable: false);
                data.SetData("PNG", false, png);
                ClipboardApi.SetDataObject(data, true);
            }
            else
            {
                using var png = new MemoryStream();
                bitmap.Save(png, ImageFormat.Png);
                png.Position = 0;
                data.SetData("PNG", false, png);
                ClipboardApi.SetDataObject(data, true);
            }
        }, ct);
    }

    private Task WriteAsync(Action write, CancellationToken ct)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Run()
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                using (clipboardMonitor?.BeginSelfWriteSuppression()) write();
                done.SetResult();
            }
            catch (OperationCanceledException) { done.SetCanceled(ct); }
            catch (Exception ex) { done.SetException(ex); }
        }

        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) Run();
        else
        {
            var thread = new Thread(Run) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        return done.Task;
    }

    private static async Task PasteAsync(Task copy, nint target, CancellationToken ct)
    {
        await copy;
        ct.ThrowIfCancellationRequested();
        var sequence = GetClipboardSequenceNumber();
        if (target == 0) throw new ArgumentException("No paste target.", nameof(target));
        await EnsureForegroundAndFocusAsync(target, 0, null, ct).ConfigureAwait(false);
        await WaitForModifiersReleasedAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (GetForegroundWindow() != target)
            await EnsureForegroundAndFocusAsync(target, 0, null, ct).ConfigureAwait(false);
        if (GetForegroundWindow() != target) throw new InvalidOperationException("Paste target lost focus.");
        if (sequence != GetClipboardSequenceNumber()) throw new InvalidOperationException("Clipboard changed before paste.");
        SendCtrlV();
    }

    private static nint GetFocusedChildHwnd(nint targetWindowHandle)
    {
        var threadId = GetWindowThreadProcessId(targetWindowHandle, out _);
        if (threadId == 0) return 0;
        var info = new GUITHREADINFO { Size = Marshal.SizeOf<GUITHREADINFO>() };
        return GetGUIThreadInfo(threadId, ref info) ? info.Focus : 0;
    }

    private static async Task EnsureForegroundAndFocusAsync(
        nint target,
        nint targetFocusHwnd,
        IFocusAnchor? focusAnchor,
        CancellationToken ct)
    {
        if (!IsWindow(target)) return;
        if (IsIconic(target)) ShowWindow(target, SW_RESTORE);

        if (GetForegroundWindow() != target)
        {
            for (var attempt = 0; attempt < 4 && GetForegroundWindow() != target; attempt++)
            {
                ForceRestoreFocus(target, targetFocusHwnd);
                focusAnchor?.TryRestoreFocus();
                await Task.Delay(attempt == 0 ? 35 : 20, ct).ConfigureAwait(false);
            }
        }
        else
        {
            // Same top-level window: restore exact child HWND or UIA DOM input if focus drifted inside it.
            if (targetFocusHwnd != 0 && IsWindow(targetFocusHwnd) && GetFocusedChildHwnd(target) != targetFocusHwnd)
            {
                ForceRestoreFocus(target, targetFocusHwnd);
            }
            if (focusAnchor?.TryRestoreFocus() == true)
            {
                await Task.Delay(15, ct).ConfigureAwait(false);
            }
            else
            {
                await Task.Delay(25, ct).ConfigureAwait(false);
            }
        }
    }

    private static void ForceRestoreFocus(nint target, nint targetFocusHwnd)
    {
        if (!IsWindow(target)) return;
        var currentFg = GetForegroundWindow();
        var myThread = GetCurrentThreadId();
        var fgThread = currentFg != 0 ? GetWindowThreadProcessId(currentFg, out _) : 0;
        var targetThread = GetWindowThreadProcessId(target, out _);

        var attachedFg = false;
        var attachedTarget = false;
        try
        {
            if (fgThread != 0 && fgThread != myThread)
                attachedFg = AttachThreadInput(myThread, fgThread, true);
            if (targetThread != 0 && targetThread != myThread && targetThread != fgThread)
                attachedTarget = AttachThreadInput(myThread, targetThread, true);

            BringWindowToTop(target);
            SetForegroundWindow(target);
            SetActiveWindow(target);
            if (targetFocusHwnd != 0 && IsWindow(targetFocusHwnd))
                SetFocus(targetFocusHwnd);
        }
        finally
        {
            if (attachedTarget) AttachThreadInput(myThread, targetThread, false);
            if (attachedFg) AttachThreadInput(myThread, fgThread, false);
        }
    }

    private static async Task WaitForModifiersReleasedAsync(CancellationToken ct)
    {
        // Wait for physical release so the user's modifier state is preserved.
        int[] modifiers = [0x12, 0x10, 0x5B, 0x5C];
        for (var i = 0; modifiers.Any(key => GetAsyncKeyState(key) < 0); i++)
        {
            if (i >= 100) throw new TimeoutException("Paste modifiers still held.");
            await Task.Delay(15, ct).ConfigureAwait(false);
        }
    }

    private static void SendCtrlV()
    {
        static INPUT Key(ushort vk, bool up = false) => new()
        {
            Type = 1,
            Data = new() { Keyboard = new() { Vk = vk, Flags = up ? 2u : 0 } }
        };
        INPUT[] keys = [Key(0x11), Key(0x56), Key(0x56, true), Key(0x11, true)];
        var size = Marshal.SizeOf<INPUT>();
        var sent = SendInput((uint)keys.Length, keys, size);
        if (sent != keys.Length)
        {
            var error = new Win32Exception();
            if (sent > 0) SendInput(2, [Key(0x56, true), Key(0x11, true)], size);
            throw error;
        }
    }
}
