using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using static CursorClip.Platform.Win32.NativeMethods;

namespace CursorClip.Platform.Clipboard;

public sealed class Win32ClipboardMonitor : IClipboardMonitor
{
    private const uint BitmapFormat = 2, Dib = 8, UnicodeText = 13, FileDrop = 15;
    private readonly uint exclude = Register("ExcludeClipboardContentFromMonitorProcessing");
    private readonly uint ignore = Register("Clipboard Viewer Ignore");
    private readonly uint history = Register("CanIncludeInClipboardHistory");
    private volatile HashSet<string> excluded = new(AppSettings.DefaultExcludedProcesses);
    private nint window;
    private int writers;
    private long suppressUntil;
    public event EventHandler<CapturedClipboardPayload>? ClipboardCaptured;

    private static uint Register(string name)
    {
        var format = RegisterClipboardFormat(name);
        return format != 0 ? format : throw new Win32Exception();
    }

    public void Start(nint ownerWindowHandle)
    {
        if (ownerWindowHandle == 0) throw new ArgumentException(nameof(ownerWindowHandle));
        if (window == ownerWindowHandle) return;
        Stop();
        if (!AddClipboardFormatListener(ownerWindowHandle)) throw new Win32Exception();
        window = ownerWindowHandle;
    }

    public void Stop()
    {
        if (window != 0) RemoveClipboardFormatListener(window);
        window = 0;
    }

    public void Dispose() => Stop();

    private static string Normalize(string name)
    {
        name = name.Trim().ToLowerInvariant();
        return name.EndsWith(".exe", StringComparison.Ordinal) ? name[..^4] : name;
    }

    public void UpdateExcludedProcesses(IEnumerable<string> processNames) =>
        excluded = processNames.Select(Normalize).ToHashSet();

    public IDisposable BeginSelfWriteSuppression(TimeSpan? duration = null)
    {
        Interlocked.Increment(ref writers);
        var end = Environment.TickCount64 + (long)(duration?.TotalMilliseconds ?? 250);
        long current;
        do
        {
            current = Interlocked.Read(ref suppressUntil);
            if (current >= end) break;
        } while (Interlocked.CompareExchange(ref suppressUntil, end, current) != current);
        return new Scope(this);
    }

    private sealed class Scope(Win32ClipboardMonitor owner) : IDisposable
    {
        private int disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0) Interlocked.Decrement(ref owner.writers);
        }
    }

    private bool Suppressed => Volatile.Read(ref writers) > 0 ||
        Environment.TickCount64 < Interlocked.Read(ref suppressUntil);

    // Forward WM_CLIPBOARDUPDATE from the registered HWND's WPF hook.
    public bool HandleWndProc(int msg)
    {
        if (msg != 0x031D || window == 0) return false;
        if (Suppressed) return true;
        CapturedClipboardPayload? payload;
        try
        {
            payload = Capture();
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException
            or ArgumentException or OverflowException or IOException)
        {
            Trace.TraceWarning("Clipboard capture failed: {0}", ex.GetType().Name);
            return true;
        }
        if (payload != null) ClipboardCaptured?.Invoke(this, payload);
        return true;
    }

    private CapturedClipboardPayload? Capture()
    {
        var sequence = GetClipboardSequenceNumber();
        var hwnd = GetForegroundWindow();
        if (GetWindowThreadProcessId(hwnd, out var pid) == 0) return null;
        using var process = Process.GetProcessById((int)pid);
        var app = Normalize(process.ProcessName);
        if (excluded.Contains(app)) return null;
        var title = new StringBuilder(1024);
        GetWindowText(hwnd, title, title.Capacity);
        for (var attempt = 0; !OpenClipboard(window); attempt++)
        {
            if (attempt >= 5) return null;
            Thread.Sleep(15);
        }
        try
        {
            if (Suppressed || sequence != GetClipboardSequenceNumber() || hwnd != GetForegroundWindow()
                || IsClipboardFormatAvailable(exclude) || IsClipboardFormatAvailable(ignore)) return null;
            // Only inspect the consent DWORD before requesting any payload.
            if (IsClipboardFormatAvailable(history) &&
                !ReadGlobal(history, (ptr, size) => size >= 4 && Marshal.ReadInt32(ptr) != 0)) return null;

            var source = new CapturedClipboardPayload { SourceApp = app, SourceWindowTitle = title.ToString() };
            if (IsClipboardFormatAvailable(FileDrop))
            {
                var drop = GetClipboardData(FileDrop);
                if (drop == 0) return null;
                var count = DragQueryFile(drop, uint.MaxValue, null, 0);
                var paths = new List<string>();
                for (uint i = 0; i < count; i++)
                {
                    var path = new StringBuilder(checked((int)DragQueryFile(drop, i, null, 0) + 1));
                    if (DragQueryFile(drop, i, path, (uint)path.Capacity) > 0) paths.Add(path.ToString());
                }
                return paths.Count == 0 ? null : source with { ContentType = ClipboardContentType.Files, FilePaths = paths };
            }
            if (IsClipboardFormatAvailable(Dib) || IsClipboardFormatAvailable(BitmapFormat))
            {
                // Windows synthesizes CF_BITMAP from CF_DIB. The clipboard owns the HBITMAP.
                var handle = GetClipboardData(BitmapFormat);
                if (handle == 0) return null;
                using var image = Image.FromHbitmap(handle);
                using var png = new MemoryStream();
                image.Save(png, ImageFormat.Png);
                return source with { ContentType = ClipboardContentType.Image, ImagePngBytes = png.ToArray(),
                    ImageWidth = image.Width, ImageHeight = image.Height };
            }
            if (!IsClipboardFormatAvailable(UnicodeText)) return null;
            var text = ReadGlobal(UnicodeText, (ptr, size) =>
            {
                var value = Marshal.PtrToStringUni(ptr, checked((int)(size / 2)));
                var end = value.IndexOf('\0');
                return end < 0 ? value : value[..end];
            });
            return string.IsNullOrEmpty(text) ? null : source with { ContentType = ClipboardContentType.Text, TextContent = text };
        }
        finally { CloseClipboard(); }
    }

    private static T? ReadGlobal<T>(uint format, Func<nint, nuint, T> read)
    {
        var handle = GetClipboardData(format);
        if (handle == 0) return default;
        var ptr = GlobalLock(handle);
        if (ptr == 0) return default;
        try { return read(ptr, GlobalSize(handle)); }
        finally { GlobalUnlock(handle); }
    }
}
