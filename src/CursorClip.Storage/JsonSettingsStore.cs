using System.Text.Json;
using CursorClip.Core.Contracts;
using CursorClip.Core.Models;

namespace CursorClip.Storage;

public sealed class JsonSettingsStore(string path) : ISettingsStore
{
    private readonly SemaphoreSlim gate = new(1);
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public AppSettings Current { get; private set; } = new();
    public string? LastRecoveryBackupPath { get; private set; }
    public event EventHandler<AppSettings>? SettingsChanged;

    public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            LastRecoveryBackupPath = null;
            if (!File.Exists(path))
                return Current = new AppSettings();

            var raw = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            try
            {
                var loaded = DeserializeSettings(raw);
                if (loaded != null && IsValid(loaded))
                    return Current = loaded;
            }
            catch (JsonException)
            {
                // Fall through to safe backup & default recovery below.
            }

            // Preserve the corrupt settings file before falling back to safe defaults.
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            var backup = $"{path}.corrupt.{stamp}.bak";
            for (var i = 1; File.Exists(backup); i++)
                backup = $"{path}.corrupt.{stamp}.{i}.bak";
            File.Move(path, backup, overwrite: false);
            LastRecoveryBackupPath = backup;
            return Current = new AppSettings();
        }
        finally { gate.Release(); }
    }

    private static AppSettings? DeserializeSettings(byte[] raw)
    {
        var payload = raw.AsSpan();
        if (payload.Length >= 3 && payload[0] == 0xEF && payload[1] == 0xBB && payload[2] == 0xBF)
            payload = payload[3..];
        return JsonSerializer.Deserialize<AppSettings>(payload);
    }

    private static bool IsValid(AppSettings s) =>
        s.OpenPanelHotkey is not null
        && !string.IsNullOrWhiteSpace(s.OpenPanelHotkey.DisplayLabel)
        && s.OpenPanelHotkey.VirtualKeyCode is >= 1 and <= 255
        && (int)s.OpenPanelHotkey.Modifiers is >= 0 and <= 15
        && s.DoubleCopyWindowMs is >= 1 and <= 60000
        && Enum.IsDefined(s.PlacementMode)
        && Enum.IsDefined(s.MultiPasteMode)
        && s.MultiPasteSeparator is not null
        && s.Retention is not null
        && (s.Retention.MaxDays is null or (>= 1 and <= 365000))
        && (s.Retention.MaxItems is null or >= 1)
        && (s.Retention.ImageMaxDays is null or (>= 1 and <= 365000))
        && Enum.IsDefined(s.OcrEngine)
        && Enum.IsDefined(s.GlassAnimationIntensity)
        && s.ExcludedProcessNames is not null
        && !s.ExcludedProcessNames.Any(string.IsNullOrWhiteSpace)
        && s.WatchedFolders is not null
        && !s.WatchedFolders.Any(string.IsNullOrWhiteSpace);

    public async Task SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            await AtomicFile.WriteAsync(path, JsonSerializer.SerializeToUtf8Bytes(settings, Options), ct);
            Current = settings;
        }
        finally { gate.Release(); }
        SettingsChanged?.Invoke(this, settings);
    }
}
