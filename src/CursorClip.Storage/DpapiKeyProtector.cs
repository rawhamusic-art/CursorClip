using System.Security.Cryptography;
using CursorClip.Core.Contracts;

namespace CursorClip.Storage;

public sealed class DpapiKeyProtector : IKeyProtector
{
    private static readonly byte[] Entropy = "CursorClip/history/v1"u8.ToArray();
    public byte[] Protect(byte[] plaintext) => ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] ciphertext) => ProtectedData.Unprotect(ciphertext, Entropy, DataProtectionScope.CurrentUser);
}

public sealed class DatabaseKeyManager(string keyFilePath, IKeyProtector protector, string? existingDatabasePath = null)
{
    public async Task<string> GetOrCreateKeyHexAsync(CancellationToken ct = default)
    {
        if (!File.Exists(keyFilePath))
        {
            if (!string.IsNullOrWhiteSpace(existingDatabasePath)
                && File.Exists(existingDatabasePath))
            {
                throw new InvalidOperationException(
                    $"暗号化鍵ファイル ({keyFilePath}) が見つかりませんが、既存の履歴データベース ({existingDatabasePath}) が存在します。" +
                    "既存履歴を保護するため新しい鍵を自動作成せず起動を停止しました。バックアップから key.dpapi を復元するか、履歴を初期化したい場合は両ファイルを別フォルダへ退避してください。");
            }

            var candidate = RandomNumberGenerator.GetBytes(32);
            try
            {
                await AtomicFile.WriteAsync(keyFilePath, protector.Protect(candidate), ct, overwrite: false).ConfigureAwait(false);
            }
            catch (IOException) when (File.Exists(keyFilePath)) { /* Another instance won. */ }
            finally { CryptographicOperations.ZeroMemory(candidate); }
        }

        byte[] key;
        try
        {
            key = protector.Unprotect(await File.ReadAllBytesAsync(keyFilePath, ct).ConfigureAwait(false));
        }
        catch (CryptographicException ex)
        {
            throw new CryptographicException(
                $"暗号化鍵 ({keyFilePath}) を現在の Windows ユーザープロファイルで復号できませんでした（DPAPI は同一 PC・同一アカウントに紐づきます）。既存の key.dpapi と history.db は上書きせず保持されています。",
                ex);
        }

        try
        {
            if (key.Length != 32) throw new CryptographicException("Invalid CursorClip key length.");
            return Convert.ToHexString(key).ToLowerInvariant();
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
