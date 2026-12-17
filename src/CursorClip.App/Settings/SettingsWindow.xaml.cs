using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using CursorClip.App.Services;
using CursorClip.Core.Models;
using ComboBox = System.Windows.Controls.ComboBox;
using ListBox = System.Windows.Controls.ListBox;
using MessageBox = System.Windows.MessageBox;

namespace CursorClip.App.Settings;

public partial class SettingsWindow : Window
{
    private readonly AppServices services;
    private readonly AppSettings original;
    private sealed record Option<T>(string Label, T Value)
    {
        public override string ToString() => Label;
    }

    public SettingsWindow(AppServices services)
    {
        this.services = services;
        original = services.SettingsStore.Current;
        InitializeComponent();
        var hotkey = original.OpenPanelHotkey;
        SetOptions(Modifiers, hotkey.Modifiers, [
            new("Alt", HotkeyModifiers.Alt),
            new("Ctrl+Shift", HotkeyModifiers.Control | HotkeyModifiers.Shift),
            new("Ctrl+Alt", HotkeyModifiers.Control | HotkeyModifiers.Alt),
            new("Win+Alt", HotkeyModifiers.Win | HotkeyModifiers.Alt)]);
        SetOptions(KeyChoice, hotkey.VirtualKeyCode,
            Enumerable.Range('A', 26).Select(k => new Option<int>(((char)k).ToString(), k))
                .Append(new("Space", 32)));
        Hold.IsChecked = original.EnableHoldToPaste;
        DoubleCopy.IsChecked = original.EnableDoubleCopyInstantEdit;
        Interval.Text = original.DoubleCopyWindowMs.ToString();
        Placement.ItemsSource = new[] { "マウスカーソル位置", "キャレット位置（カーソルへフォールバック）" };
        Placement.SelectedIndex = (int)original.PlacementMode;
        PasteMode.ItemsSource = new[] { "改行等で結合して一括貼り付け", "1件ずつ連続貼り付け" };
        PasteMode.SelectedIndex = (int)original.MultiPasteMode;
        SeparatorText.Text = original.MultiPasteSeparator.Replace("\\", "\\\\").Replace("\r", "\\r")
            .Replace("\n", "\\n").Replace("\t", "\\t");
        Ocr.IsChecked = original.EnableBackgroundOcr;
        UrlMetadata.IsChecked = original.EnableUrlMetadataFetch;
        Startup.IsChecked = original.LaunchAtWindowsStartup;
        var policy = original.Retention;
        SetLimits(Days, policy.MaxDays, [1, 7, 30, 90, 365], "日");
        SetLimits(CountLimit, policy.MaxItems, [30, 100, 500, 1000, 10000, 100000], "件");
        SetLimits(ImageDays, policy.ImageMaxDays, [1, 7, 30, 90], "日");
        ExcludePinned.IsChecked = policy.ExcludePinnedFromLimits;
        DatabasePath.Text = services.Paths.DatabasePath;
        foreach (var name in original.ExcludedProcessNames) Excluded.Items.Add(name);
        foreach (var path in original.WatchedFolders) Watched.Items.Add(path);
        SyncPath.Text = original.SnippetSyncFolderPath;
    }

    private static void SetOptions<T>(ComboBox box, T value, IEnumerable<Option<T>> options)
    {
        var choices = options.ToList();
        int index = choices.FindIndex(o => EqualityComparer<T>.Default.Equals(o.Value, value));
        if (index < 0)
        {
            index = choices.Count;
            choices.Add(new($"{value}", value));
        }
        box.ItemsSource = choices;
        box.SelectedIndex = index;
    }

    private static void SetLimits(ComboBox box, int? current, int[] values, string unit) =>
        SetOptions(box, current, values.Select(n => new Option<int?>($"{n:N0}{unit}", n))
            .Append(new(unit == "日" ? "無期限" : "無制限", null)));

    private RetentionPolicy Policy() => original.Retention with
    {
        MaxDays = ((Option<int?>)Days.SelectedItem).Value,
        MaxItems = ((Option<int?>)CountLimit.SelectedItem).Value,
        ImageMaxDays = ((Option<int?>)ImageDays.SelectedItem).Value,
        ExcludePinnedFromLimits = ExcludePinned.IsChecked == true
    };

    private async void OnLoaded(object sender, RoutedEventArgs e) => await DialogActions.Run(this, RefreshStats);

    private async Task RefreshStats()
    {
        var stats = await services.HistoryRepository.GetStatsAsync();
        Statistics.Text = $"総件数 {stats.TotalCount:N0}　ピン留め {stats.PinnedCount:N0}　画像 {stats.ImageCount:N0}　DB {stats.DatabaseSizeBytes / 1048576d:N2} MB";
    }

    private async void Prune(object sender, RoutedEventArgs e)
    {
        if (!DialogActions.Confirm(this, "画面で選んだ条件で履歴を整理します。削除した履歴はキャンセルしても戻りません。続けますか？")) return;
        await DialogActions.Run(this, async () =>
        {
            int count = await services.HistoryRepository.PruneAsync(Policy());
            await RefreshStats();
            MessageBox.Show(this, $"{count:N0} 件を削除しました。", Title);
        });
    }

    private static void AddUnique(ListBox list, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var match = list.Items.Cast<string>().FirstOrDefault(s => s.Equals(value, StringComparison.OrdinalIgnoreCase));
        if (match == null) list.Items.Add(value);
        list.SelectedItem = match ?? value;
        list.ScrollIntoView(list.SelectedItem);
    }

    private void AddProcess(object sender, RoutedEventArgs e)
    {
        var name = Path.GetFileName(ProcessName.Text.Trim().Trim('"'));
        AddUnique(Excluded, name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name);
        ProcessName.Clear();
    }

    private void RemoveProcess(object sender, RoutedEventArgs e) => Excluded.Items.Remove(Excluded.SelectedItem);
    private void Defaults(object sender, RoutedEventArgs e)
    {
        Excluded.Items.Clear();
        foreach (var name in AppSettings.DefaultExcludedProcesses) Excluded.Items.Add(name);
    }

    private string? PickFolder()
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog();
        return dialog.ShowDialog(new OwnerHandle(this)) == System.Windows.Forms.DialogResult.OK ? dialog.SelectedPath : null;
    }

    private sealed class OwnerHandle(Window owner) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle => new System.Windows.Interop.WindowInteropHelper(owner).Handle;
    }

    private void AddFolder(object sender, RoutedEventArgs e) => AddUnique(Watched, PickFolder());
    private void RemoveFolder(object sender, RoutedEventArgs e) => Watched.Items.Remove(Watched.SelectedItem);
    private void BrowseSync(object sender, RoutedEventArgs e) => SyncPath.Text = PickFolder() ?? SyncPath.Text;

    private Task Sync(bool export) => DialogActions.Run(this, async () =>
    {
        var folder = SyncPath.Text.Trim();
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
            throw new DirectoryNotFoundException("同期フォルダを選択してください。");
        var path = Path.Combine(folder, "snippets.json");
        if (export && File.Exists(path) && !DialogActions.Confirm(this, "同期先の snippets.json を上書きしますか？")) return;
        await DialogActions.Transfer(this, services, export, path);
    });

    private async void SyncExport(object sender, RoutedEventArgs e) => await Sync(true);
    private async void SyncImport(object sender, RoutedEventArgs e) => await Sync(false);
    private async void Export(object sender, RoutedEventArgs e) => await DialogActions.PickFile(this, services, true);
    private async void Import(object sender, RoutedEventArgs e) => await DialogActions.PickFile(this, services, false);
    private void Cancel(object sender, RoutedEventArgs e) => Close();

    private async void Save(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(Interval.Text, out int ms) || ms is < 200 or > 1000)
        {
            MessageBox.Show(this, "連打判定時間は 200～1000 ms で入力してください。", Title);
            Interval.Focus();
            return;
        }
        var modifier = (Option<HotkeyModifiers>)Modifiers.SelectedItem;
        var key = (Option<int>)KeyChoice.SelectedItem;
        var hotkey = original.OpenPanelHotkey;
        if (modifier.Value != hotkey.Modifiers || key.Value != hotkey.VirtualKeyCode)
            hotkey = new() { Modifiers = modifier.Value, VirtualKeyCode = key.Value, DisplayLabel = $"{modifier.Label}+{key.Label}" };

        var settings = original with
        {
            OpenPanelHotkey = hotkey,
            EnableHoldToPaste = Hold.IsChecked == true,
            EnableDoubleCopyInstantEdit = DoubleCopy.IsChecked == true,
            DoubleCopyWindowMs = ms,
            PlacementMode = (PanelPlacementMode)Placement.SelectedIndex,
            MultiPasteMode = (MultiPasteMode)PasteMode.SelectedIndex,
            MultiPasteSeparator = Regex.Replace(SeparatorText.Text, @"\\[rnt\\]", m => Regex.Unescape(m.Value)),
            EnableBackgroundOcr = Ocr.IsChecked == true,
            EnableUrlMetadataFetch = UrlMetadata.IsChecked == true,
            LaunchAtWindowsStartup = Startup.IsChecked == true,
            Retention = Policy(),
            ExcludedProcessNames = Excluded.Items.Cast<string>().ToArray(),
            WatchedFolders = Watched.Items.Cast<string>().ToArray(),
            SnippetSyncFolderPath = string.IsNullOrWhiteSpace(SyncPath.Text) ? null : SyncPath.Text.Trim()
        };
        await DialogActions.Run(this, async () =>
        {
            await services.SettingsStore.SaveAsync(settings);
            Close();
        });
    }
}

internal static class DialogActions
{
    public static bool Confirm(Window owner, string message) =>
        MessageBox.Show(owner, message, owner.Title, MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    public static async Task Run(Window owner, Func<Task> action)
    {
        if (!owner.IsEnabled) return;
        owner.IsEnabled = false;
        try { await action(); }
        catch (Exception ex) { MessageBox.Show(owner, ex.Message, owner.Title, MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { owner.IsEnabled = true; }
    }

    public static async Task PickFile(Window owner, AppServices services, bool export, Func<Task>? refresh = null)
    {
        Microsoft.Win32.FileDialog dialog = export
            ? new Microsoft.Win32.SaveFileDialog { FileName = "snippets.json" }
            : new Microsoft.Win32.OpenFileDialog();
        dialog.Filter = "JSON (*.json)|*.json";
        if (dialog.ShowDialog(owner) != true) return;
        await Run(owner, async () =>
        {
            await Transfer(owner, services, export, dialog.FileName);
            if (!export && refresh != null) await refresh();
        });
    }

    public static async Task Transfer(Window owner, AppServices services, bool export, string path)
    {
        var repo = services.SnippetRepository;
        if (export)
        {
            var package = await repo.ExportAsync();
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temp, JsonSerializer.SerializeToUtf8Bytes(package, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }
            MessageBox.Show(owner, $"{package.Snippets.Count} 件を書き出しました。画像はパスのみです。", owner.Title);
        }
        else
        {
            var package = JsonSerializer.Deserialize<SnippetExportPackage>(await File.ReadAllBytesAsync(path));
            if (package is not { SchemaVersion: 1, Snippets: not null, Folders: not null })
                throw new InvalidDataException("対応していないスニペット形式です。");
            if (!Confirm(owner, $"{package.Snippets.Count} 件を読み込みます。同じ ID の項目は上書きされます。続けますか？")) return;
            int count = await repo.ImportAsync(package);
            MessageBox.Show(owner, $"{count} 件を読み込みました。", owner.Title);
        }
    }
}
