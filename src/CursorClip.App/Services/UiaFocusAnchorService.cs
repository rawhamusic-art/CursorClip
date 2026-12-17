using System.Runtime.InteropServices;
using System.Windows.Automation;
using CursorClip.Core.Contracts;

namespace CursorClip.App.Services;

/// <summary>
/// Captures the UI Automation focused element (including individual DOM inputs inside
/// Chromium / Edge / Electron apps) so multi-paste can restore focus back to the original
/// target field if the user moves focus mid-paste.
/// </summary>
public sealed class UiaFocusAnchorService : IFocusAnchorService
{
    private static readonly TimeSpan UiaTimeout = TimeSpan.FromMilliseconds(120);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    public IFocusAnchor? CaptureFocusedElement(nint targetWindowHandle)
    {
        if (targetWindowHandle == 0) return null;
        _ = GetWindowThreadProcessId(targetWindowHandle, out var targetPid);
        if (targetPid == 0) return null;

        var element = RunBounded(() =>
        {
            var focused = AutomationElement.FocusedElement;
            if (focused == null) return null;
            return focused.Current.ProcessId == (int)targetPid ? focused : null;
        });

        return element == null ? null : new UiaFocusAnchor(element);
    }

    private static T? RunBounded<T>(Func<T?> action)
    {
        try
        {
            var task = Task.Run(() =>
            {
                try { return action(); }
                catch { return default; }
            });
            return task.Wait(UiaTimeout) ? task.Result : default;
        }
        catch
        {
            return default;
        }
    }

    private sealed class UiaFocusAnchor(AutomationElement element) : IFocusAnchor
    {
        private bool _disposed;

        public bool TryRestoreFocus()
        {
            if (_disposed) return false;
            return RunBounded(() =>
            {
                var current = AutomationElement.FocusedElement;
                if (current != null && Automation.Compare(current, element))
                    return false; // Already focused on the original target element; do not disturb caret.

                element.SetFocus();
                return true;
            });
        }

        public void Dispose() => _disposed = true;
    }
}
