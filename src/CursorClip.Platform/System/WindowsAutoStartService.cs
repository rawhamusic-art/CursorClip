using CursorClip.Core.Contracts;
using Microsoft.Win32;

namespace CursorClip.Platform.Startup;

public sealed class WindowsAutoStartService : IAutoStartService
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "CursorClip";

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Run);
        return key?.GetValue(Name) is string command && !string.IsNullOrWhiteSpace(command);
    }

    public void SetEnabled(bool enabled, string? executablePath = null)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Run, writable: true)
            ?? (enabled ? Registry.CurrentUser.CreateSubKey(Run) : null);
        if (!enabled)
        {
            key?.DeleteValue(Name, false);
            return;
        }

        var path = executablePath ?? Environment.ProcessPath ?? throw new InvalidOperationException();
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        key!.SetValue(Name, $"\"{Path.GetFullPath(path)}\"");
    }
}
