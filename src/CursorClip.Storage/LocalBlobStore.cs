using System.Security.Cryptography;
using System.Text;
using CursorClip.Core.Contracts;

namespace CursorClip.Storage;

public sealed class LocalBlobStore : IBlobStore
{
    private readonly Func<byte[], byte[]>? generate;
    public string BlobsDirectory { get; }
    public string FaviconsDirectory { get; }

    public LocalBlobStore(string rootDir, Func<byte[], byte[]>? thumbnailGenerator = null)
        : this(Path.Combine(rootDir, "blobs"), Path.Combine(rootDir, "favicons"), thumbnailGenerator) { }

    public LocalBlobStore(string blobsDirectory, string faviconsDirectory, Func<byte[], byte[]>? thumbnailGenerator = null)
    {
        BlobsDirectory = Directory.CreateDirectory(blobsDirectory).FullName;
        FaviconsDirectory = Directory.CreateDirectory(faviconsDirectory).FullName;
        generate = thumbnailGenerator;
    }

    private static string Extension(string extension) => extension.TrimStart('.').ToLowerInvariant() switch
    {
        "png" or "jpg" or "jpeg" or "webp" or "ico" or "gif" or "bmp" => "." + extension.TrimStart('.').ToLowerInvariant(),
        _ => throw new ArgumentException("Unsupported image extension.", nameof(extension))
    };

    public async Task<(string ImagePath, string ThumbnailPath)> SaveImageAsync(byte[] imageBytes, string extension, CancellationToken ct = default)
    {
        var prefix = Path.Combine(BlobsDirectory, Guid.NewGuid().ToString("N"));
        var image = prefix + Extension(extension);
        var thumb = prefix + "_thumb" + (generate == null ? Extension(extension) : ".png");
        await AtomicFile.WriteAsync(image, imageBytes, ct, false).ConfigureAwait(false);
        try
        {
            await AtomicFile.WriteAsync(thumb, generate?.Invoke(imageBytes) ?? imageBytes, ct, false).ConfigureAwait(false);
            return (image, thumb);
        }
        catch { File.Delete(image); throw; }
    }

    public async Task<string> SaveFaviconAsync(string key, byte[] bytes, string extension, CancellationToken ct = default)
    {
        var path = Path.Combine(FaviconsDirectory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + Extension(extension));
        await AtomicFile.WriteAsync(path, bytes, ct).ConfigureAwait(false);
        return path;
    }

    public void DeleteIfExists(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (string.Equals(dir, BlobsDirectory, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(dir, FaviconsDirectory, StringComparison.OrdinalIgnoreCase))
            File.Delete(full);
    }
}
