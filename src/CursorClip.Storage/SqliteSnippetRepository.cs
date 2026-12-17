using System.Text.Json;
using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using Microsoft.Data.Sqlite;

namespace CursorClip.Storage;

public sealed class SqliteSnippetRepository(string dbPath, string encryptionKeyHex) : ISnippetRepository
{
    private readonly Session db = new(dbPath, encryptionKeyHex);

    public Task InitializeAsync(CancellationToken ct = default) => db.Run(ct, () => db.Execute("""
        CREATE TABLE IF NOT EXISTS snippet_folders(
            id TEXT PRIMARY KEY, parent_id TEXT REFERENCES snippet_folders(id) ON DELETE SET NULL DEFERRABLE INITIALLY DEFERRED,
            name TEXT NOT NULL, sort_order INTEGER NOT NULL DEFAULT 0, created_at_utc INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS snippets(
            id TEXT PRIMARY KEY, folder_id TEXT REFERENCES snippet_folders(id) ON DELETE SET NULL,
            title TEXT NOT NULL, content_type INTEGER NOT NULL, text_content TEXT NOT NULL DEFAULT '',
            image_path TEXT, shortcut_alias TEXT, sort_order INTEGER NOT NULL DEFAULT 0,
            created_at_utc INTEGER NOT NULL, updated_at_utc INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS idx_snippet_folder ON snippets(folder_id);
        """));

    private IReadOnlyList<SnippetFolder> Folders() => db.Read("SELECT * FROM snippet_folders ORDER BY sort_order,name",
        r => new SnippetFolder
        {
            Id = r.GetString(0), ParentId = r.IsDBNull(1) ? null : r.GetString(1),
            Name = r.GetString(2), SortOrder = r.GetInt32(3),
            CreatedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(4))
        });

    public Task<IReadOnlyList<SnippetFolder>> GetFoldersAsync(CancellationToken ct = default) => db.Run(ct, Folders);

    private void SaveFolder(SnippetFolder f) => db.Execute("""
        INSERT INTO snippet_folders VALUES(@p0,@p1,@p2,@p3,@p4)
        ON CONFLICT(id) DO UPDATE SET parent_id=excluded.parent_id,name=excluded.name,sort_order=excluded.sort_order
        """, f.Id, f.ParentId, f.Name, f.SortOrder, f.CreatedAtUtc.ToUnixTimeMilliseconds());

    private void CheckHierarchy()
    {
        using var cmd = db.Command("""
            WITH RECURSIVE reachable(id) AS (
                SELECT id FROM snippet_folders WHERE parent_id IS NULL
                UNION ALL SELECT f.id FROM snippet_folders f JOIN reachable r ON f.parent_id=r.id
            )
            SELECT 1 FROM snippet_folders WHERE id NOT IN (SELECT id FROM reachable) LIMIT 1
            """);
        if (cmd.ExecuteScalar() != null) throw new InvalidDataException("Cycle or missing parent in snippet folders.");
    }

    public Task<SnippetFolder> UpsertFolderAsync(SnippetFolder folder, CancellationToken ct = default) =>
        db.Run(ct, () => db.Transaction(() =>
        {
            SaveFolder(folder);
            CheckHierarchy();
            return folder;
        }));

    public Task<bool> DeleteFolderAsync(string folderId, CancellationToken ct = default) =>
        db.Run(ct, () => db.Execute("DELETE FROM snippet_folders WHERE id=@p0", folderId) > 0);

    private static SnippetItem Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0), FolderId = r.IsDBNull(1) ? null : r.GetString(1), Title = r.GetString(2),
        ContentType = (ClipboardContentType)r.GetInt32(3), TextContent = r.GetString(4),
        ImagePath = r.IsDBNull(5) ? null : r.GetString(5), ShortcutAlias = r.IsDBNull(6) ? null : r.GetString(6),
        SortOrder = r.GetInt32(7), CreatedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(8)),
        UpdatedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(9))
    };

    private IReadOnlyList<SnippetItem> Snippets(string? folderId, string? searchText) => db.Read("""
        SELECT * FROM snippets WHERE (@p0 IS NULL OR folder_id=@p0)
        AND (@p1='' OR instr(lower(title),lower(@p1)) OR instr(lower(text_content),lower(@p1))
            OR instr(lower(shortcut_alias),lower(@p1))) ORDER BY sort_order,title
        """, Map, folderId, searchText?.Trim() ?? "");

    public Task<IReadOnlyList<SnippetItem>> GetSnippetsAsync(string? folderId = null, string? searchText = null, CancellationToken ct = default) =>
        db.Run(ct, () => Snippets(folderId, searchText));

    public Task<SnippetItem?> GetSnippetByIdAsync(string id, CancellationToken ct = default) =>
        db.Run(ct, () => db.Read("SELECT * FROM snippets WHERE id=@p0", Map, id).SingleOrDefault());

    private SnippetItem Save(SnippetItem s)
    {
        db.Execute("""
            INSERT INTO snippets VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)
            ON CONFLICT(id) DO UPDATE SET folder_id=excluded.folder_id,title=excluded.title,
                content_type=excluded.content_type,text_content=excluded.text_content,image_path=excluded.image_path,
                shortcut_alias=excluded.shortcut_alias,sort_order=excluded.sort_order,updated_at_utc=excluded.updated_at_utc
            """, s.Id, s.FolderId, s.Title, s.ContentType, s.TextContent, s.ImagePath, s.ShortcutAlias,
            s.SortOrder, s.CreatedAtUtc.ToUnixTimeMilliseconds(), s.UpdatedAtUtc.ToUnixTimeMilliseconds());
        return s;
    }

    public Task<SnippetItem> UpsertSnippetAsync(SnippetItem snippet, CancellationToken ct = default) =>
        db.Run(ct, () => Save(snippet with { UpdatedAtUtc = DateTimeOffset.UtcNow }));

    public Task<bool> DeleteSnippetAsync(string id, CancellationToken ct = default) =>
        db.Run(ct, () => db.Execute("DELETE FROM snippets WHERE id=@p0", id) > 0);

    public Task<SnippetExportPackage> ExportAsync(CancellationToken ct = default) =>
        db.Run(ct, () => db.Transaction(() => new SnippetExportPackage { Folders = Folders(), Snippets = Snippets(null, null) }));

    public Task<int> ImportAsync(SnippetExportPackage package, bool replaceExisting = false, CancellationToken ct = default) =>
        db.Run(ct, () => db.Transaction(() =>
        {
            if (package.SchemaVersion != 1 || package.Folders == null || package.Snippets == null)
                throw new InvalidDataException("Invalid snippet package.");
            if (replaceExisting) db.Execute("DELETE FROM snippets; DELETE FROM snippet_folders;");
            foreach (var folder in package.Folders)
            {
                ct.ThrowIfCancellationRequested();
                SaveFolder(folder);
            }
            CheckHierarchy();
            foreach (var snippet in package.Snippets)
            {
                ct.ThrowIfCancellationRequested();
                Save(snippet);
            }
            return package.Snippets.Count;
        }));

    public async Task ExportToFileAsync(string path, CancellationToken ct = default) =>
        await AtomicFile.WriteAsync(path, JsonSerializer.SerializeToUtf8Bytes(await ExportAsync(ct),
            new JsonSerializerOptions { WriteIndented = true }), ct);

    public async Task<int> ImportFromFileAsync(string path, bool replaceExisting = false, CancellationToken ct = default) =>
        await ImportAsync(JsonSerializer.Deserialize<SnippetExportPackage>(await File.ReadAllBytesAsync(path, ct))
            ?? throw new InvalidDataException("Empty snippet package."), replaceExisting, ct);

    public void Dispose() => db.Dispose();
}
