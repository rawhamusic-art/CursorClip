using CursorClip.Core.Models;

namespace CursorClip.Core.Contracts;

public interface ISettingsStore
{
    AppSettings Current { get; }
    event EventHandler<AppSettings>? SettingsChanged;

    Task<AppSettings> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(AppSettings settings, CancellationToken ct = default);
}

public interface IBlobStore
{
    string BlobsDirectory { get; }
    string FaviconsDirectory { get; }

    Task<(string ImagePath, string ThumbnailPath)> SaveImageAsync(byte[] imageBytes, string extension, CancellationToken ct = default);
    Task<string> SaveFaviconAsync(string key, byte[] bytes, string extension, CancellationToken ct = default);
    void DeleteIfExists(string? path);
}
