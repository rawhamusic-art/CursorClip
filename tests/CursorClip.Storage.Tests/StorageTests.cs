using System.Diagnostics;
using System.Security.Cryptography;
using CursorClip.Core.Models;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace CursorClip.Storage.Tests;

public sealed class StorageTests(ITestOutputHelper output) : IDisposable
{
    private readonly AppDataPaths paths = new(Directory.CreateTempSubdirectory("CursorClip-").FullName);
    private readonly string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    private SqliteHistoryRepository History() => new(paths.DatabasePath, key);
    private static ClipboardItem Item(string text) => new() { TextContent = text, ContentHash = text };
    private static HistoryQuery Search(string text) => new() { SearchText = text };

    public void Dispose() => Directory.Delete(paths.RootDir, true);

    [Fact]
    public async Task ConcurrentDpapiCreationAndEncryptedReopen()
    {
        var protector = new DpapiKeyProtector();
        var manager = new DatabaseKeyManager(paths.KeyFilePath, protector);
        var keys = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => manager.GetOrCreateKeyHexAsync()));
        var hex = Assert.Single(keys.Distinct());
        Assert.Matches("^[a-f0-9]{64}$", hex);
        var bytes = File.ReadAllBytes(paths.KeyFilePath);
        Assert.NotEqual(Convert.FromHexString(hex), bytes);
        Assert.Equal(Convert.FromHexString(hex), protector.Unprotect(bytes));
        using (var repo = new SqliteHistoryRepository(paths.DatabasePath, hex))
        {
            await repo.InitializeAsync();
            await repo.AddOrPromoteAsync(Item("secret marker"));
        }
        Assert.False(File.ReadAllBytes(paths.DatabasePath).AsSpan().StartsWith("SQLite format 3"u8));
        Assert.Throws<SqliteException>(() => SqliteConnectionFactory.Open(paths.DatabasePath, key));
        using var reopened = new SqliteHistoryRepository(paths.DatabasePath, await manager.GetOrCreateKeyHexAsync());
        Assert.Equal("secret marker", (await reopened.GetLatestAsync())!.TextContent);
        bytes[^1] ^= 1;
        File.WriteAllBytes(paths.KeyFilePath, bytes);
        await Assert.ThrowsAnyAsync<CryptographicException>(() => manager.GetOrCreateKeyHexAsync());
        Assert.Equal(bytes, File.ReadAllBytes(paths.KeyFilePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditsPromotionAndSearch(bool temporary)
    {
        using var repo = History();
        if (!temporary) await repo.InitializeAsync();
        repo.SetTemporaryMode(temporary);
        var first = await repo.AddOrPromoteAsync(Item("東京都庁 Alpha\"beta") with { SourceApp = "oldapp" });
        var promoted = await repo.AddOrPromoteAsync(first with { Id = "other", SourceApp = "Editor", SourceWindowTitle = "window" });
        Assert.Equal(first.Id, promoted.Id);
        Assert.Equal(2, promoted.UseCount);
        Assert.Equal("window", (await repo.GetByIdAsync(first.Id))!.SourceWindowTitle);
        Assert.Empty(await repo.QueryAsync(Search("oldapp")));
        foreach (var word in new[] { "東京都", "都", "東京", "LP", "pHa", "ha\"be", "東京 EDITOR", "京都庁 beta" })
            Assert.Equal(first.Id, Assert.Single(await repo.QueryAsync(Search(word))).Id);
        Assert.Empty(await repo.QueryAsync(Search("東京 missing")));
        Assert.True(await repo.SetPinnedAsync(first.Id, true));
        var image = await repo.AddOrPromoteAsync(Item("") with { ContentType = ClipboardContentType.Image });
        Assert.True(await repo.UpdateImageAsync(image.Id, "img", "thumb", 50, 20, "png", "abc"));
        Assert.Equal(50, (await repo.GetByIdAsync(image.Id))!.ImageWidth);
        Assert.True(await repo.UpdateOcrTextAsync(image.Id, "認識された文字"));
        Assert.Single(await repo.QueryAsync(Search("された") with { ContentType = ClipboardContentType.Image }));
        Assert.Empty(await repo.QueryAsync(Search("された") with { ContentType = ClipboardContentType.Text }));
        Assert.True(await repo.UpdateUrlMetadataAsync(first.Id, "Title", "Description", "icon"));
        Assert.Single(await repo.QueryAsync(Search("tit RIP")));
        Assert.True(await repo.UpdateTextAsync(first.Id, "12345", "123", "new"));
        Assert.Empty(await repo.QueryAsync(Search("beta")));
        Assert.Single(await repo.QueryAsync(new() { MinChars = 5, MaxChars = 5, PinnedOnly = true }));
        Assert.Empty(await repo.QueryAsync(new() { MinChars = 6 }));
        Assert.Equal(first.Id, Assert.Single(await repo.QueryAsync(new() { Limit = 1 })).Id);
        Assert.Equal(image.Id, Assert.Single(await repo.QueryAsync(new() { Offset = 1 })).Id);
        Assert.True(await repo.MarkUsedAsync(first.Id));
        Assert.Equal(3, (await repo.GetByIdAsync(first.Id))!.UseCount);
        var stats = await repo.GetStatsAsync();
        Assert.Equal((2, 1, 1), (stats.TotalCount, stats.PinnedCount, stats.ImageCount));
        Assert.True(await repo.DeleteAsync(first.Id));
        Assert.False(await repo.DeleteAsync(first.Id));
        Assert.Empty(await repo.QueryAsync(Search("12345")));
        if (temporary) Assert.False(File.Exists(paths.DatabasePath));
        else Assert.Equal(new FileInfo(paths.DatabasePath).Length, stats.DatabaseSizeBytes);
    }

    [Fact]
    public async Task TemporaryModeHidesPinsAndDiscardsAllChanges()
    {
        using var repo = History();
        await repo.InitializeAsync();
        var pin = await repo.AddOrPromoteAsync(Item("private") with { IsPinned = true });
        repo.SetTemporaryMode(true);
        Assert.Empty(await repo.QueryAsync(new()));
        Assert.Null(await repo.GetLatestAsync());
        Assert.Null(await repo.GetByIdAsync(pin.Id));
        Assert.False(await repo.DeleteAsync(pin.Id));
        var temp = await repo.AddOrPromoteAsync(Item("private"));
        Assert.True(temp.IsEphemeral);
        Assert.NotEqual(pin.Id, temp.Id);
        Assert.Equal(1, (await repo.GetStatsAsync()).EphemeralCount);
        repo.SetTemporaryMode(false);
        Assert.Null(await repo.GetByIdAsync(temp.Id));
        Assert.Equal(pin.Id, Assert.Single(await repo.QueryAsync(new() { PinnedOnly = true })).Id);
    }

    [Fact]
    public async Task PruningAndFtsConsistency()
    {
        using var repo = History();
        await repo.InitializeAsync();
        var now = DateTimeOffset.UtcNow;
        foreach (int age in new[] { 100, 40, 20, 5, 2, 1 })
            await repo.AddOrPromoteAsync(Item("record" + age) with
            {
                IsPinned = age == 100, LastUsedAtUtc = now.AddDays(-age),
                ContentType = age == 20 ? ClipboardContentType.Image : ClipboardContentType.Text
            });
        Assert.Equal(2, await repo.PruneAsync(new() { ImageMaxDays = 10, MaxItems = null }));
        Assert.Equal(1, await repo.PruneAsync(new() { MaxItems = 2 }));
        Assert.Equal(new[] { "record100", "record1", "record2" },
            (await repo.QueryAsync(Search("record"))).Select(x => x.TextContent));
        using var db = SqliteConnectionFactory.Open(paths.DatabasePath, key);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM clipboard_items_fts";
        Assert.Equal(3L, cmd.ExecuteScalar());
        Assert.Equal(1, await repo.PruneAsync(new() { ExcludePinnedFromLimits = false }));
    }

    [Fact]
    public async Task SnippetsRoundTripAndRollback()
    {
        using var repo = new SqliteSnippetRepository(paths.DatabasePath, key);
        await repo.InitializeAsync();
        var parent = await repo.UpsertFolderAsync(new() { Name = "Z" });
        var child = await repo.UpsertFolderAsync(new() { Name = "A", ParentId = parent.Id });
        await Assert.ThrowsAsync<InvalidDataException>(() => repo.UpsertFolderAsync(parent with { ParentId = child.Id }));
        var item = await repo.UpsertSnippetAsync(new() { FolderId = child.Id, Title = "test", TextContent = "例文" });
        await repo.UpsertSnippetAsync(item with { Title = "Updated" });
        Assert.Empty(await repo.GetSnippetsAsync(parent.Id));
        Assert.Equal("Updated", Assert.Single(await repo.GetSnippetsAsync(child.Id, "例")).Title);
        var file = Path.Combine(paths.RootDir, "export.json");
        await repo.ExportToFileAsync(file);
        Assert.True(await repo.DeleteFolderAsync(child.Id));
        Assert.Null((await repo.GetSnippetByIdAsync(item.Id))!.FolderId);
        Assert.True(await repo.DeleteSnippetAsync(item.Id));
        var extra = await repo.UpsertSnippetAsync(new() { Title = "extra" });
        Assert.Equal(1, await repo.ImportFromFileAsync(file));
        Assert.Equal(2, (await repo.GetSnippetsAsync()).Count);
        Assert.Equal(1, await repo.ImportFromFileAsync(file, true));
        Assert.Null(await repo.GetSnippetByIdAsync(extra.Id));
        Assert.Equal(parent.Id, (await repo.GetFoldersAsync()).Single(x => x.Id == child.Id).ParentId);
        await Assert.ThrowsAsync<SqliteException>(() => repo.ImportAsync(new() { Snippets = [item] }, true));
        Assert.Equal(child.Id, (await repo.GetSnippetByIdAsync(item.Id))!.FolderId);
    }

    [Fact]
    public async Task AtomicSettingsAndScopedBlobDeletion()
    {
        var store = new JsonSettingsStore(paths.SettingsPath);
        AppSettings? changed = null;
        store.SettingsChanged += (_, value) => changed = value;
        await store.SaveAsync(await store.LoadAsync());
        await store.SaveAsync(new() { DoubleCopyWindowMs = 712, WatchedFolders = ["日本語"] });
        Assert.Same(store.Current, changed);
        var loaded = await new JsonSettingsStore(paths.SettingsPath).LoadAsync();
        Assert.Equal(712, loaded.DoubleCopyWindowMs);
        Assert.Equal("日本語", Assert.Single(loaded.WatchedFolders));
        var blobs = new LocalBlobStore(paths.RootDir, _ => [4]);
        var (image, thumb) = await blobs.SaveImageAsync([1, 2], ".png");
        Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(thumb));
        Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(image));
        var icon = await blobs.SaveFaviconAsync("../outside", [5], "ico");
        Assert.Equal(paths.FaviconsDir, Path.GetDirectoryName(icon));
        await Assert.ThrowsAsync<ArgumentException>(() => blobs.SaveImageAsync([1], "../bad"));
        blobs.DeleteIfExists(paths.SettingsPath);
        Assert.True(File.Exists(paths.SettingsPath));
        blobs.DeleteIfExists(image);
        Assert.False(File.Exists(image));
    }

    [Fact]
    public async Task ConcurrentConnectionsPromoteOnceAndEmptyHashesStayDistinct()
    {
        using var first = History();
        using var second = History();
        await first.InitializeAsync();
        await second.InitializeAsync();
        await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() =>
            (i % 2 == 0 ? first : second).AddOrPromoteAsync(Item("shared")))));
        Assert.Equal(16, Assert.Single(await first.QueryAsync(new())).UseCount);
        await first.AddOrPromoteAsync(Item(""));
        await second.AddOrPromoteAsync(Item(""));
        Assert.Equal(3, (await first.GetStatsAsync()).TotalCount);
    }

    [Fact]
    public async Task DuplicateIdRollsBackBatchAndIndex()
    {
        using var repo = History();
        await repo.InitializeAsync();
        var first = Item("rollback");
        await Assert.ThrowsAsync<SqliteException>(() => repo.AddRangeAsync([first, Item("different") with { Id = first.Id }]));
        Assert.Empty(await repo.QueryAsync(new()));
        using var db = SqliteConnectionFactory.Open(paths.DatabasePath, key);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM clipboard_items_fts";
        Assert.Equal(0L, cmd.ExecuteScalar());
    }
    [Fact]
    public async Task BatchSearch()
    {
        using var repo = History();
        await repo.InitializeAsync();
        await repo.AddRangeAsync(Enumerable.Range(0, 2000).Select(i => Item($"検索対象 {i:D4}")));
        Assert.Equal(2000, (await repo.GetStatsAsync()).TotalCount);
        var timer = Stopwatch.StartNew();
        var result = await repo.QueryAsync(Search("索対象 1789"));
        timer.Stop();
        output.WriteLine($"FTS5: {timer.Elapsed.TotalMilliseconds:F2} ms");
        Assert.Equal("検索対象 1789", Assert.Single(result).TextContent);
        Assert.True(timer.ElapsedMilliseconds < 200);
    }

    [Fact]
    public async Task TemporaryModeDeduplicatesIdenticalImagesAndPreservesOriginalPath()
    {
        using var repo = History();
        await repo.InitializeAsync();
        repo.SetTemporaryMode(true);

        var img1 = new ClipboardItem
        {
            ContentType = ClipboardContentType.Image,
            ContentHash = "sha256-same-image",
            ImagePath = Path.Combine(paths.RootDir, "temp1.png"),
            ThumbnailPath = Path.Combine(paths.RootDir, "temp1.png"),
            ImageWidth = 64,
            ImageHeight = 64,
            ImageFormat = "png"
        };
        var img2 = img1 with
        {
            Id = Guid.NewGuid().ToString("N"),
            ImagePath = Path.Combine(paths.RootDir, "temp2.png"),
            ThumbnailPath = Path.Combine(paths.RootDir, "temp2.png")
        };

        var saved1 = await repo.AddOrPromoteAsync(img1);
        var saved2 = await repo.AddOrPromoteAsync(img2);

        Assert.True(saved1.IsEphemeral);
        Assert.Equal(saved1.Id, saved2.Id);
        Assert.Equal(img1.ImagePath, saved2.ImagePath);
        Assert.NotEqual(img2.ImagePath, saved2.ImagePath);
        Assert.Equal(2, saved2.UseCount);
    }

    [Fact]
    public async Task MissingKeyWithExistingDatabaseHaltsWithoutOverwriting()
    {
        using var repo = History();
        await repo.InitializeAsync();
        await repo.AddOrPromoteAsync(Item("important-history"));
        Assert.True(File.Exists(paths.DatabasePath));

        var missingKeyPath = Path.Combine(paths.RootDir, "missing.dpapi");
        var manager = new DatabaseKeyManager(missingKeyPath, new DpapiKeyProtector(), paths.DatabasePath);
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.GetOrCreateKeyHexAsync());
        Assert.False(File.Exists(missingKeyPath));
        Assert.True(File.Exists(paths.DatabasePath));
    }

    [Fact]
    public async Task CorruptSettingsFileIsBackedUpAndFallsBackToDefaults()
    {
        File.WriteAllText(paths.SettingsPath, "{ invalid json !!!");
        var store = new JsonSettingsStore(paths.SettingsPath);
        var loaded = await store.LoadAsync();
        Assert.NotNull(loaded);
        Assert.Equal("Alt+V", loaded.OpenPanelHotkey.DisplayLabel);
        Assert.NotNull(store.LastRecoveryBackupPath);
        Assert.True(File.Exists(store.LastRecoveryBackupPath));
        Assert.Equal("{ invalid json !!!", File.ReadAllText(store.LastRecoveryBackupPath!));
        Assert.False(File.Exists(paths.SettingsPath));
    }

    [Fact]
    public async Task BomPrefixedSettingsFileLoadsWithoutReset()
    {
        var custom = new AppSettings
        {
            EnableUrlMetadataFetch = false,
            LaunchAtWindowsStartup = true,
            Retention = new RetentionPolicy { MaxDays = 90, MaxItems = 5000, ImageMaxDays = 60 }
        };
        var json = System.Text.Json.JsonSerializer.Serialize(custom);
        File.WriteAllText(paths.SettingsPath, json, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var store = new JsonSettingsStore(paths.SettingsPath);
        var loaded = await store.LoadAsync();
        Assert.Null(store.LastRecoveryBackupPath);
        Assert.True(File.Exists(paths.SettingsPath));
        Assert.False(loaded.EnableUrlMetadataFetch);
        Assert.True(loaded.LaunchAtWindowsStartup);
        Assert.Equal(90, loaded.Retention.MaxDays);
        Assert.Equal(5000, loaded.Retention.MaxItems);
    }

    [Theory]
    [InlineData("{\"Retention\":null}")]
    [InlineData("{\"Retention\":{\"MaxDays\":2147483647}}")]
    [InlineData("{\"OpenPanelHotkey\":{\"Modifiers\":16,\"VirtualKeyCode\":86,\"DisplayLabel\":\"Alt+V\"}}")]
    [InlineData("{\"OpenPanelHotkey\":{\"Modifiers\":1,\"VirtualKeyCode\":256,\"DisplayLabel\":\"Alt+V\"}}")]
    public async Task SemanticallyCorruptSettingsFileIsBackedUpAndFallsBackToDefaults(string corruptJson)
    {
        File.WriteAllText(paths.SettingsPath, corruptJson);
        var store = new JsonSettingsStore(paths.SettingsPath);
        var loaded = await store.LoadAsync();
        Assert.NotNull(loaded.Retention);
        Assert.Equal(30, loaded.Retention.MaxDays);
        Assert.Equal("Alt+V", loaded.OpenPanelHotkey.DisplayLabel);
        Assert.NotNull(store.LastRecoveryBackupPath);
        Assert.True(File.Exists(store.LastRecoveryBackupPath));
        Assert.Equal(corruptJson, File.ReadAllText(store.LastRecoveryBackupPath!));
    }

    [Fact]
    public async Task MissingKeyWithZeroByteDatabaseHaltsWithoutOverwriting()
    {
        Directory.CreateDirectory(paths.RootDir);
        File.WriteAllBytes(paths.DatabasePath, Array.Empty<byte>());
        var missingKeyPath = Path.Combine(paths.RootDir, "missing-zero.dpapi");
        var manager = new DatabaseKeyManager(missingKeyPath, new DpapiKeyProtector(), paths.DatabasePath);
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.GetOrCreateKeyHexAsync());
        Assert.False(File.Exists(missingKeyPath));
    }

    [Fact]
    public async Task SchemaVersionIsRecordedAndNewerVersionIsRejected()
    {
        using (var repo = History())
        {
            await repo.InitializeAsync();
        }

        using (var db = SqliteConnectionFactory.Open(paths.DatabasePath, key))
        {
            using var readCmd = db.CreateCommand();
            readCmd.CommandText = "PRAGMA user_version;";
            Assert.Equal((long)SqliteHistoryRepository.CurrentSchemaVersion, Convert.ToInt64(readCmd.ExecuteScalar()));

            using var bumpCmd = db.CreateCommand();
            bumpCmd.CommandText = "PRAGMA user_version = 99;";
            bumpCmd.ExecuteNonQuery();
        }

        using var newerRepo = History();
        await Assert.ThrowsAsync<InvalidOperationException>(() => newerRepo.InitializeAsync());
    }
}
