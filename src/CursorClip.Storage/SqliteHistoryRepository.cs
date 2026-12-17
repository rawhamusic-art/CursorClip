using System.Text.Json;
using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using Microsoft.Data.Sqlite;

namespace CursorClip.Storage;

public sealed class SqliteHistoryRepository(string dbPath, string encryptionKeyHex) : IHistoryRepository
{
    private readonly Session db = new(dbPath, encryptionKeyHex);
    private readonly Dictionary<string, ClipboardItem> memory = new();
    private volatile bool temporary;
    public bool IsTemporaryModeActive => temporary;

    public void SetTemporaryMode(bool enabled)
    {
        lock (db)
        {
            if (!enabled) memory.Clear();
            temporary = enabled;
        }
    }

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS clipboard_items (
            id TEXT PRIMARY KEY, content_type INTEGER NOT NULL,
            text_content TEXT NOT NULL DEFAULT '', preview_text TEXT NOT NULL DEFAULT '',
            ocr_text TEXT NOT NULL DEFAULT '', char_count INTEGER NOT NULL DEFAULT 0,
            content_hash TEXT NOT NULL, image_path TEXT, thumbnail_path TEXT,
            image_width INTEGER, image_height INTEGER, image_format TEXT, color_hex TEXT,
            url TEXT, url_title TEXT, url_description TEXT, url_favicon_path TEXT,
            file_paths_json TEXT, source_app TEXT, source_window_title TEXT,
            is_pinned INTEGER NOT NULL DEFAULT 0, created_at_utc INTEGER NOT NULL,
            last_used_at_utc INTEGER NOT NULL, use_count INTEGER NOT NULL DEFAULT 1
        );
        CREATE INDEX IF NOT EXISTS idx_items_last_used ON clipboard_items(last_used_at_utc DESC);
        CREATE INDEX IF NOT EXISTS idx_items_hash ON clipboard_items(content_hash);
        CREATE INDEX IF NOT EXISTS idx_items_type ON clipboard_items(content_type);
        CREATE INDEX IF NOT EXISTS idx_items_pinned ON clipboard_items(is_pinned DESC, last_used_at_utc DESC);
        CREATE VIRTUAL TABLE IF NOT EXISTS clipboard_items_fts USING fts5(
            item_id UNINDEXED, text_content, ocr_text, url_title, url_description, source_app, tokenize='trigram');
        CREATE TRIGGER IF NOT EXISTS history_insert AFTER INSERT
        ON clipboard_items BEGIN
            INSERT INTO clipboard_items_fts(rowid, item_id, text_content, ocr_text, url_title, url_description, source_app)
            VALUES(new.rowid, new.id, new.text_content, new.ocr_text,
                new.url_title, new.url_description, new.source_app);
        END;
        CREATE TRIGGER IF NOT EXISTS history_delete AFTER DELETE
        ON clipboard_items BEGIN
            DELETE FROM clipboard_items_fts WHERE rowid=old.rowid;
        END;
        CREATE TRIGGER IF NOT EXISTS history_update AFTER UPDATE OF text_content, ocr_text, url_title, url_description, source_app
        ON clipboard_items BEGIN
            DELETE FROM clipboard_items_fts WHERE rowid=old.rowid;
            INSERT INTO clipboard_items_fts(rowid, item_id, text_content, ocr_text, url_title, url_description, source_app)
            VALUES(new.rowid, new.id, new.text_content, new.ocr_text,
                new.url_title, new.url_description, new.source_app);
        END;
        """;

    public const int CurrentSchemaVersion = 1;

    public Task InitializeAsync(CancellationToken ct = default) => db.Run(ct, () => db.Transaction(() =>
    {
        using var check = db.Command("PRAGMA user_version;");
        var version = Convert.ToInt32(check.ExecuteScalar() ?? 0);
        if (version > CurrentSchemaVersion)
            throw new InvalidOperationException(
                $"履歴データベースのスキーマ版 (v{version}) がこのアプリ対応版 (v{CurrentSchemaVersion}) より新しいため起動を中止しました。データを保護するため変更は行っていません。");

        db.Execute(Schema);
        if (version < CurrentSchemaVersion)
            db.Execute($"PRAGMA user_version = {CurrentSchemaVersion};");
        return 0;
    }));

    private static ClipboardItem Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        ContentType = (ClipboardContentType)r.GetInt32(1),
        TextContent = r.GetString(2),
        PreviewText = r.GetString(3),
        OcrText = r.GetString(4),
        CharCount = r.GetInt32(5),
        ContentHash = r.GetString(6),
        ImagePath = r.IsDBNull(7) ? null : r.GetString(7),
        ThumbnailPath = r.IsDBNull(8) ? null : r.GetString(8),
        ImageWidth = r.IsDBNull(9) ? null : r.GetInt32(9),
        ImageHeight = r.IsDBNull(10) ? null : r.GetInt32(10),
        ImageFormat = r.IsDBNull(11) ? null : r.GetString(11),
        ColorHex = r.IsDBNull(12) ? null : r.GetString(12),
        Url = r.IsDBNull(13) ? null : r.GetString(13),
        UrlTitle = r.IsDBNull(14) ? null : r.GetString(14),
        UrlDescription = r.IsDBNull(15) ? null : r.GetString(15),
        UrlFaviconPath = r.IsDBNull(16) ? null : r.GetString(16),
        FilePaths = r.IsDBNull(17) ? [] : JsonSerializer.Deserialize<string[]>(r.GetString(17)) ?? [],
        SourceApp = r.IsDBNull(18) ? null : r.GetString(18),
        SourceWindowTitle = r.IsDBNull(19) ? null : r.GetString(19),
        IsPinned = r.GetBoolean(20),
        CreatedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(21)),
        LastUsedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(22)),
        UseCount = r.GetInt32(23),
    };

    private ClipboardItem? Find(string id) => temporary ? memory.GetValueOrDefault(id)
        : db.Read("SELECT * FROM clipboard_items WHERE id=@p0", Map, id).SingleOrDefault();

    public Task<ClipboardItem?> GetByIdAsync(string id, CancellationToken ct = default) => db.Run(ct, () => Find(id));

    public Task<ClipboardItem?> GetLatestAsync(CancellationToken ct = default) => db.Run(ct, () => temporary
        ? memory.Values.MaxBy(x => x.LastUsedAtUtc)
        : db.Read("SELECT * FROM clipboard_items ORDER BY last_used_at_utc DESC, rowid DESC LIMIT 1", Map).FirstOrDefault());

    public Task<ClipboardItem> AddOrPromoteAsync(ClipboardItem item, CancellationToken ct = default) =>
        db.Run(ct, () => temporary ? Add(item) : db.Transaction(() => Add(item)));

    public Task AddRangeAsync(IEnumerable<ClipboardItem> items, CancellationToken ct = default) =>
        db.Run(ct, () =>
        {
            int InsertAll()
            {
                foreach (var item in items)
                {
                    ct.ThrowIfCancellationRequested();
                    Add(item);
                }
                return 0;
            }
            return temporary ? InsertAll() : db.Transaction(InsertAll);
        });

    private ClipboardItem Add(ClipboardItem item)
    {
        if (!temporary && item.IsEphemeral) throw new InvalidOperationException("Cannot persist temporary history.");
        if (!string.IsNullOrEmpty(item.ContentHash))
        {
            var existing = temporary ? memory.Values.FirstOrDefault(x => x.ContentHash == item.ContentHash)
                : db.Read("SELECT * FROM clipboard_items WHERE content_hash=@p0 ORDER BY last_used_at_utc DESC LIMIT 1",
                    Map, item.ContentHash).FirstOrDefault();
            if (existing != null)
            {
                var promoted = Used(existing) with
                {
                    SourceApp = item.SourceApp ?? existing.SourceApp,
                    SourceWindowTitle = item.SourceWindowTitle ?? existing.SourceWindowTitle
                };
                if (temporary) memory[existing.Id] = promoted;
                else db.Execute("""
                    UPDATE clipboard_items SET last_used_at_utc=@p0, use_count=@p1, source_app=@p2,
                        source_window_title=@p3 WHERE id=@p4
                    """, promoted.LastUsedAtUtc.ToUnixTimeMilliseconds(), promoted.UseCount,
                    promoted.SourceApp, promoted.SourceWindowTitle, existing.Id);
                return promoted;
            }
        }

        var x = item with { IsEphemeral = temporary, CharCount = item.TextContent.Length };
        if (temporary) memory.Add(x.Id, x);
        else db.Execute("""
            INSERT INTO clipboard_items (
                id, content_type, text_content, preview_text, ocr_text,
                char_count, content_hash, image_path, thumbnail_path, image_width,
                image_height, image_format, color_hex, url, url_title,
                url_description, url_favicon_path, file_paths_json, source_app, source_window_title,
                is_pinned, created_at_utc, last_used_at_utc, use_count)
            VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14, @p15, @p16, @p17, @p18, @p19, @p20, @p21, @p22, @p23)
            """,
            x.Id, x.ContentType, x.TextContent, x.PreviewText,
            x.OcrText, x.CharCount, x.ContentHash, x.ImagePath,
            x.ThumbnailPath, x.ImageWidth, x.ImageHeight, x.ImageFormat,
            x.ColorHex, x.Url, x.UrlTitle, x.UrlDescription,
            x.UrlFaviconPath, JsonSerializer.Serialize(x.FilePaths), x.SourceApp, x.SourceWindowTitle,
            x.IsPinned, x.CreatedAtUtc.ToUnixTimeMilliseconds(), x.LastUsedAtUtc.ToUnixTimeMilliseconds(), x.UseCount);
        return x;
    }

    private static ClipboardItem Used(ClipboardItem x) => x with { UseCount = x.UseCount + 1, LastUsedAtUtc = DateTimeOffset.UtcNow };

    private static readonly string[] Fields = ["text_content", "ocr_text", "url_title", "url_description", "source_app"];

    public Task<IReadOnlyList<ClipboardItem>> QueryAsync(HistoryQuery query, CancellationToken ct = default) =>
        db.Run<IReadOnlyList<ClipboardItem>>(ct, () =>
        {
            var text = query.SearchText?.Trim() ?? "";
            var words = text.Length < 3 ? (text.Length == 0 ? Array.Empty<string>() : [text])
                : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (temporary)
                return memory.Values.Where(x => (!query.PinnedOnly || x.IsPinned)
                    && (query.ContentType == null || query.ContentType == x.ContentType)
                    && (query.MinChars == null || x.CharCount >= query.MinChars)
                    && (query.MaxChars == null || x.CharCount <= query.MaxChars)
                    && words.All(w => new[] { x.TextContent, x.OcrText, x.UrlTitle, x.UrlDescription, x.SourceApp }
                        .Any(s => s?.Contains(w, StringComparison.OrdinalIgnoreCase) == true)))
                    .OrderByDescending(x => x.IsPinned).ThenByDescending(x => x.LastUsedAtUtc)
                    .Skip(query.Offset).Take(query.Limit).ToList();

            var args = new List<object>();
            string Bind(object value) { args.Add(value); return "@p" + (args.Count - 1); }
            var filters = new List<string> { "1" };
            var phrases = new List<string>();
            foreach (var word in words)
            {
                if (word.EnumerateRunes().Count() >= 3)
                    phrases.Add("\"" + word.Replace("\"", "\"\"") + "\"");
                else
                {
                    var param = Bind(word);
                    filters.Add("(" + string.Join(" OR ", Fields.Select(f => $"instr(lower({f}),lower({param}))>0")) + ")");
                }
            }
            if (phrases.Count > 0)
                filters.Add($"rowid IN (SELECT rowid FROM clipboard_items_fts WHERE clipboard_items_fts MATCH {Bind(string.Join(" AND ", phrases))})");
            if (query.PinnedOnly) filters.Add("is_pinned=1");
            if (query.ContentType is { } type) filters.Add("content_type=" + Bind(type));
            if (query.MinChars is { } min) filters.Add("char_count>=" + Bind(min));
            if (query.MaxChars is { } max) filters.Add("char_count<=" + Bind(max));
            return db.Read($"""
                SELECT * FROM clipboard_items WHERE {string.Join(" AND ", filters)}
                ORDER BY is_pinned DESC, last_used_at_utc DESC, rowid DESC
                LIMIT {Bind(Math.Max(0, query.Limit))} OFFSET {Bind(query.Offset)}
                """, Map, args.ToArray());
        });

    private Task<bool> Change(string id, CancellationToken ct, Func<ClipboardItem, ClipboardItem> edit,
        string assignments, params object?[] values) => db.Run(ct, () =>
    {
        if (!temporary)
            return db.Execute($"UPDATE clipboard_items SET {assignments} WHERE id=@p0", [id, .. values]) > 0;
        if (!memory.TryGetValue(id, out var item)) return false;
        memory[id] = edit(item);
        return true;
    });

    public Task<bool> SetPinnedAsync(string id, bool isPinned, CancellationToken ct = default) =>
        Change(id, ct, x => x with { IsPinned = isPinned }, "is_pinned=@p1", isPinned);

    public Task<bool> MarkUsedAsync(string id, CancellationToken ct = default) =>
        Change(id, ct, Used, "last_used_at_utc=@p1,use_count=use_count+1", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    public Task<bool> UpdateTextAsync(string id, string newText, string newPreviewText, string newContentHash, CancellationToken ct = default) =>
        Change(id, ct, x => x with { TextContent = newText, PreviewText = newPreviewText, ContentHash = newContentHash, CharCount = newText.Length },
            "text_content=@p1,preview_text=@p2,content_hash=@p3,char_count=@p4", newText, newPreviewText, newContentHash, newText.Length);

    public Task<bool> UpdateOcrTextAsync(string id, string ocrText, CancellationToken ct = default) =>
        Change(id, ct, x => x with { OcrText = ocrText }, "ocr_text=@p1", ocrText);

    public Task<bool> UpdateUrlMetadataAsync(string id, string? title, string? description, string? faviconPath, CancellationToken ct = default) =>
        Change(id, ct, x => x with { UrlTitle = title, UrlDescription = description, UrlFaviconPath = faviconPath },
            "url_title=@p1,url_description=@p2,url_favicon_path=@p3", title, description, faviconPath);

    public Task<bool> UpdateImageAsync(string id, string imagePath, string? thumbnailPath, int width, int height,
        string format, string contentHash, CancellationToken ct = default) =>
        Change(id, ct, x => x with { ImagePath = imagePath, ThumbnailPath = thumbnailPath, ImageWidth = width,
            ImageHeight = height, ImageFormat = format, ContentHash = contentHash },
            "image_path=@p1,thumbnail_path=@p2,image_width=@p3,image_height=@p4,image_format=@p5,content_hash=@p6",
            imagePath, thumbnailPath, width, height, format, contentHash);

    public Task<bool> DeleteAsync(string id, CancellationToken ct = default) => db.Run(ct, () =>
        temporary ? memory.Remove(id) : db.Execute("DELETE FROM clipboard_items WHERE id=@p0", id) > 0);

    public Task<int> PruneAsync(RetentionPolicy policy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return db.Run(ct, () => temporary ? 0 : db.Transaction(() =>
        {
            var eligible = policy.ExcludePinnedFromLimits ? "is_pinned=0" : "1";
            var now = DateTimeOffset.UtcNow;
            int deleted = 0;
            if (policy.MaxDays is int days)
                deleted += db.Execute($"DELETE FROM clipboard_items WHERE {eligible} AND last_used_at_utc < @p0",
                    now.AddDays(-days).ToUnixTimeMilliseconds());
            if (policy.ImageMaxDays is int images)
                deleted += db.Execute($"DELETE FROM clipboard_items WHERE {eligible} AND content_type=1 AND last_used_at_utc < @p0",
                    now.AddDays(-images).ToUnixTimeMilliseconds());
            if (policy.MaxItems is int count)
                deleted += db.Execute($"""
                    DELETE FROM clipboard_items WHERE rowid IN (
                        SELECT rowid FROM clipboard_items WHERE {eligible}
                        ORDER BY last_used_at_utc DESC, rowid DESC LIMIT -1 OFFSET @p0)
                    """, count);
            return deleted;
        }));
    }

    public Task<HistoryStats> GetStatsAsync(CancellationToken ct = default) => db.Run(ct, () =>
        temporary ? new HistoryStats(memory.Count, memory.Values.Count(x => x.IsPinned),
            memory.Values.Count(x => x.ContentType == ClipboardContentType.Image), 0, true, memory.Count)
        : db.Read("SELECT count(*),total(is_pinned),total(content_type=1) FROM clipboard_items",
            r => new HistoryStats(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2),
                new FileInfo(dbPath).Length, false, 0)).Single());

    public void Dispose()
    {
        lock (db)
        {
            memory.Clear();
            db.Dispose();
        }
    }
}
