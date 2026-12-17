namespace CursorClip.Storage;

public sealed class AppDataPaths(string? rootDir = null)
{
    public string RootDir { get; } = Path.GetFullPath(rootDir ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CursorClip"));
    public string DatabasePath => Path.Combine(RootDir, "history.db");
    public string KeyFilePath => Path.Combine(RootDir, "key.dpapi");
    public string SettingsPath => Path.Combine(RootDir, "settings.json");
    public string StartupReadyPath => Path.Combine(RootDir, "startup.ready");
    public string BlobsDir => Path.Combine(RootDir, "blobs");
    public string FaviconsDir => Path.Combine(RootDir, "favicons");
    public string OcrModelsDir => Path.Combine(RootDir, "ocr-models");
}

internal static class AtomicFile
{
    public static async Task WriteAsync(string path, byte[] bytes, CancellationToken ct, bool overwrite = true)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await fs.WriteAsync(bytes, ct).ConfigureAwait(false);
                await fs.FlushAsync(ct).ConfigureAwait(false);
                fs.Flush(flushToDisk: true);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp, path, overwrite);
        }
        finally { File.Delete(temp); }
    }
}
