using CursorClip.Core.Contracts;
using CursorClip.Core.Models;

namespace CursorClip.Platform.Files;

public sealed class WatcherRecentFilesService : IRecentFilesService
{
    private readonly List<FileSystemWatcher> watchers = new();
    private readonly System.Threading.Timer timer;
    private string[] paths = [];
    private bool disposed;
    public event EventHandler? FilesChanged;

    public WatcherRecentFilesService()
    {
        timer = new(_ => FilesChanged?.Invoke(this, EventArgs.Empty));
        ConfigureFolders([]);
    }

    public void ConfigureFolders(IEnumerable<string> folders)
    {
        var configured = folders.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        if (configured.Length == 0)
            configured = [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                          Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)];
        lock (watchers)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Reset();
            paths = configured.Where(Directory.Exists).Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var path in paths)
            {
                try
                {
                    var watcher = new FileSystemWatcher(path);
                    watchers.Add(watcher);
                    watcher.Created += Changed;
                    watcher.Deleted += Changed;
                    watcher.Changed += Changed;
                    watcher.Renamed += Changed;
                    watcher.EnableRaisingEvents = true;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    // A folder may disappear or deny monitoring while still allowing enumeration.
                }
            }
        }
    }

    private static bool Ignore(string name) =>
        name.StartsWith("~$", StringComparison.Ordinal) ||
        name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase);

    private const FileAttributes Excluded = FileAttributes.Hidden | FileAttributes.System | FileAttributes.Temporary;

    private void Changed(object sender, FileSystemEventArgs args)
    {
        if (Ignore(args.Name ?? "") && (args is not RenamedEventArgs rename || Ignore(rename.OldName ?? ""))) return;
        if (args.ChangeType is WatcherChangeTypes.Created or WatcherChangeTypes.Changed)
        {
            var file = new FileInfo(args.FullPath);
            if (file.Exists && (file.Attributes & Excluded) != 0) return;
        }
        lock (watchers)
            if (!disposed && watchers.Contains((FileSystemWatcher)sender))
                timer.Change(250, Timeout.Infinite);
    }

    public IReadOnlyList<RecentFileEntry> GetRecentFiles(int maxCount = 50, string? searchFilter = null)
    {
        if (maxCount <= 0) return [];
        var entries = new List<RecentFileEntry>();
        foreach (var path in paths)
        {
            try
            {
                foreach (var file in new DirectoryInfo(path).EnumerateFiles())
                {
                    if (Ignore(file.Name) || !file.Name.Contains(searchFilter ?? "", StringComparison.OrdinalIgnoreCase)
                        || (file.Attributes & Excluded) != 0)
                        continue;
                    entries.Add(new(file.FullName, file.Name, path, file.Length, file.LastWriteTimeUtc, false));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return entries.OrderByDescending(f => f.LastWriteTimeUtc).Take(maxCount).ToArray();
    }

    private void Reset()
    {
        timer.Change(Timeout.Infinite, Timeout.Infinite);
        foreach (var watcher in watchers) watcher.Dispose();
        watchers.Clear();
    }

    public void Dispose()
    {
        lock (watchers)
        {
            if (disposed) return;
            disposed = true;
            Reset();
            timer.Dispose();
        }
    }
}
