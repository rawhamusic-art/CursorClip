using CursorClip.Core.Models;

namespace CursorClip.Core.Contracts;

public interface ISnippetRepository : IDisposable
{
    Task InitializeAsync(CancellationToken ct = default);

    Task<IReadOnlyList<SnippetFolder>> GetFoldersAsync(CancellationToken ct = default);
    Task<SnippetFolder> UpsertFolderAsync(SnippetFolder folder, CancellationToken ct = default);
    Task<bool> DeleteFolderAsync(string folderId, CancellationToken ct = default);

    Task<IReadOnlyList<SnippetItem>> GetSnippetsAsync(string? folderId = null, string? searchText = null, CancellationToken ct = default);
    Task<SnippetItem?> GetSnippetByIdAsync(string id, CancellationToken ct = default);
    Task<SnippetItem> UpsertSnippetAsync(SnippetItem snippet, CancellationToken ct = default);
    Task<bool> DeleteSnippetAsync(string id, CancellationToken ct = default);

    Task<SnippetExportPackage> ExportAsync(CancellationToken ct = default);
    Task<int> ImportAsync(SnippetExportPackage package, bool replaceExisting = false, CancellationToken ct = default);
}
