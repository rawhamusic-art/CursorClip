using System.ComponentModel;
using System.Runtime.InteropServices;
using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using static CursorClip.Platform.Win32.NativeMethods;

namespace CursorClip.Platform.Placement;

public sealed class Win32WindowPlacementService : IWindowPlacementService
{
    public PanelPlacementResult ClampToMonitor(double anchorXPixel, double anchorYPixel,
        double panelWidthDip, double panelHeightDip, double firstRowOffsetYDip, MonitorBounds monitor)
    {
        static double Clamp(double value, double origin, double span, double scale, double size)
        {
            var min = origin / scale + 8;
            return Math.Clamp(value, min, Math.Max(min, (origin + span) / scale - size - 8));
        }

        var x = monitor.DpiScaleX;
        var y = monitor.DpiScaleY;
        return new(
            Clamp(anchorXPixel / x - 24, monitor.WorkAreaLeft, monitor.WorkAreaWidth, x, panelWidthDip),
            Clamp(anchorYPixel / y - firstRowOffsetYDip, monitor.WorkAreaTop, monitor.WorkAreaHeight, y, panelHeightDip),
            x);
    }

    public PanelPlacementResult CalculatePanelPlacement(double panelWidthDip, double panelHeightDip,
        double firstRowOffsetYDip, PanelPlacementMode mode)
    {
        Point anchor;
        if ((mode != PanelPlacementMode.ActiveCaretWithCursorFallback || !TryCaret(out anchor))
            && !GetCursorPos(out anchor))
            throw new Win32Exception();

        var handle = MonitorFromPoint(anchor, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(handle, ref info)) throw new Win32Exception();
        if (GetDpiForMonitor(handle, 0, out var x, out var y) != 0 || x == 0 || y == 0)
            x = y = 96;
        var w = info.Work;
        return ClampToMonitor(anchor.X, anchor.Y, panelWidthDip, panelHeightDip, firstRowOffsetYDip,
            new(w.Left, w.Top, w.Right - w.Left, w.Bottom - w.Top, x / 96d, y / 96d));
    }

    private static bool TryCaret(out Point point)
    {
        point = default;
        var info = new GUITHREADINFO { Size = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(0, ref info) || info.Caret == 0) return false;
        var rect = info.CaretRect;
        if (rect.Bottom <= rect.Top || rect.Right < rect.Left) return false;
        point = new(rect.Left, rect.Bottom);
        return ClientToScreen(info.Caret, ref point);
    }
}
