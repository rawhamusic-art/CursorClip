using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using CursorClip.App.Services;
using CursorClip.Core.Models;

namespace CursorClip.App.ViewModels;

public enum PanelTab { History, Snippets, RecentFiles }

public sealed class MainPanelViewModel(AppServices services) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private int _historyVersion, _snippetVersion, _fileVersion;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new(name));
    }

    private PanelTab _activeTab;
    public PanelTab ActiveTab { get => _activeTab; set => Set(ref _activeTab, value); }
    private string _searchText = "";
    public string SearchText { get => _searchText; set => Set(ref _searchText, value); }
    private ClipboardContentType? _selectedTypeFilter;
    public ClipboardContentType? SelectedTypeFilter { get => _selectedTypeFilter; set => Set(ref _selectedTypeFilter, value); }
    private bool _isTypeChordActive;
    public bool IsTypeChordActive { get => _isTypeChordActive; set => Set(ref _isTypeChordActive, value); }
    private bool _isCharSliderVisible;
    public bool IsCharSliderVisible { get => _isCharSliderVisible; set => Set(ref _isCharSliderVisible, value); }
    private int _minCharFilter;
    public int MinCharFilter { get => _minCharFilter; set => Set(ref _minCharFilter, Math.Clamp(value, 0, 5000)); }
    private int _maxCharFilter;
    public int MaxCharFilter { get => _maxCharFilter; set => Set(ref _maxCharFilter, Math.Clamp(value, 0, 5000)); }
    private bool _isPreviewExpanded;
    public bool IsPreviewExpanded { get => _isPreviewExpanded; set => Set(ref _isPreviewExpanded, value); }
    private bool _isTemporaryModeActive = services.HistoryRepository.IsTemporaryModeActive;
    public bool IsTemporaryModeActive { get => _isTemporaryModeActive; set => Set(ref _isTemporaryModeActive, value); }
    private bool _isHoldSessionActive;
    public bool IsHoldSessionActive { get => _isHoldSessionActive; set => Set(ref _isHoldSessionActive, value); }
    private string _statusMessage = "";
    public string StatusMessage { get => _statusMessage; set => Set(ref _statusMessage, value); }
    private string? _selectedSnippetFolderId;
    public string? SelectedSnippetFolderId { get => _selectedSnippetFolderId; set => Set(ref _selectedSnippetFolderId, value); }
    public ObservableCollection<HistoryItemViewModel> HistoryItems { get; } = [];
    public ObservableCollection<SnippetFolder> SnippetFolders { get; } = [];
    public ObservableCollection<SnippetItem> Snippets { get; } = [];
    public ObservableCollection<RecentFileEntry> RecentFiles { get; } = [];

    public void ClearHistory()
    {
        _historyVersion++;
        HistoryItems.Clear();
    }

    public async Task RefreshHistoryAsync()
    {
        var version = ++_historyVersion;
        var query = new HistoryQuery
        {
            SearchText = SearchText,
            ContentType = SelectedTypeFilter,
            MinChars = MinCharFilter == 0 ? null : MinCharFilter,
            MaxChars = MaxCharFilter is 0 or 5000 ? null : MaxCharFilter
        };
        // SQLite executes synchronously under its connection lock.
        var rows = await Task.Run(() => services.HistoryRepository.QueryAsync(query));
        if (version != _historyVersion) return;
        HistoryItems.Clear();
        foreach (var row in rows) HistoryItems.Add(new(row));
    }

    public async Task RefreshSnippetsAsync()
    {
        var version = ++_snippetVersion;
        var repo = services.SnippetRepository;
        var folders = await Task.Run(() => repo.GetFoldersAsync());
        if (version != _snippetVersion) return;
        if (!folders.Any(f => f.Id == SelectedSnippetFolderId)) SelectedSnippetFolderId = null;
        var folderId = SelectedSnippetFolderId;
        var items = await Task.Run(() => repo.GetSnippetsAsync(folderId));
        if (version != _snippetVersion) return;
        SnippetFolders.Clear();
        foreach (var folder in folders) SnippetFolders.Add(folder);
        Snippets.Clear();
        foreach (var item in items) Snippets.Add(item);
    }

    public async Task RefreshRecentFiles(string? filter = null)
    {
        var version = ++_fileVersion;
        var entries = await Task.Run(() => services.RecentFilesService.GetRecentFiles(searchFilter: filter));
        if (version != _fileVersion) return;
        RecentFiles.Clear();
        foreach (var entry in entries)
            RecentFiles.Add(entry);
    }

    public Task<bool> TogglePinAsync(HistoryItemViewModel item) =>
        services.HistoryRepository.SetPinnedAsync(item.Id, !item.IsPinned);

    public Task<bool> DeleteAsync(HistoryItemViewModel item) => services.HistoryRepository.DeleteAsync(item.Id);

    public void ToggleTemporaryMode() => services.SetTemporaryMode(!IsTemporaryModeActive);
}
