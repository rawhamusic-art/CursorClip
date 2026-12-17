using Microsoft.Data.Sqlite;

namespace CursorClip.Storage;

public static class SqliteConnectionFactory
{
    static SqliteConnectionFactory() => SQLitePCL.Batteries_V2.Init();

    public static SqliteConnection Open(string dbPath, string encryptionKeyHex)
    {
        if (encryptionKeyHex.Length != 64 || !encryptionKeyHex.All(Uri.IsHexDigit))
            throw new ArgumentException("Expected a 32-byte hexadecimal key.", nameof(encryptionKeyHex));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dbPath))!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false, DefaultTimeout = 5
        }.ToString());
        try
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = $"PRAGMA key = '{encryptionKeyHex}';";
            cmd.ExecuteNonQuery();
            cmd.CommandText = "PRAGMA cipher_version;";
            if (cmd.ExecuteScalar() is not string { Length: > 0 })
                throw new InvalidOperationException("SQLCipher unavailable.");
            cmd.CommandText = "SELECT count(*) FROM sqlite_master;";
            cmd.ExecuteScalar();
            cmd.CommandText = """
                PRAGMA busy_timeout = 5000;
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;
                PRAGMA foreign_keys = ON;
                """;
            cmd.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }
}

// Keep one non-pooled connection per repository to avoid deriving the key on every query.
internal sealed class Session(string path, string key) : IDisposable
{
    private SqliteConnection? connection;
    private SqliteTransaction? transaction;
    private bool disposed;

    public Task<T> Run<T>(CancellationToken ct, Func<T> action)
    {
        lock (this)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(action());
        }
    }

    public T Transaction<T>(Func<T> action)
    {
        using var tx = Db.BeginTransaction();
        transaction = tx;
        try
        {
            var result = action();
            tx.Commit();
            return result;
        }
        finally { transaction = null; }
    }

    private SqliteConnection Db => connection ??= SqliteConnectionFactory.Open(path, key);

    public SqliteCommand Command(string sql, params object?[] args)
    {
        var cmd = Db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        for (int i = 0; i < args.Length; i++)
            cmd.Parameters.AddWithValue($"@p{i}", args[i] ?? DBNull.Value);
        return cmd;
    }

    public int Execute(string sql, params object?[] args)
    {
        using var cmd = Command(sql, args);
        return cmd.ExecuteNonQuery();
    }

    public List<T> Read<T>(string sql, Func<SqliteDataReader, T> map, params object?[] args)
    {
        using var cmd = Command(sql, args);
        using var reader = cmd.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(map(reader));
        return rows;
    }

    public void Dispose()
    {
        lock (this)
        {
            disposed = true;
            connection?.Dispose();
        }
    }
}
