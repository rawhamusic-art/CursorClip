using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using CursorClip.App.Services;
using CursorClip.App.ViewModels;
using CursorClip.Core.Models;
using Button = System.Windows.Controls.Button;
using ListBox = System.Windows.Controls.ListBox;
using Controls = System.Windows.Controls;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace CursorClip.App.Views;

public partial class MainPanelWindow : Window
{
    private readonly AppServices _services;
    private readonly IAppDialogs _dialogs;
    private readonly MainPanelViewModel _vm;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private HwndSource? _source;
    private nint _target;
    private bool _isDialogOpen;
    private MultiPasteMode _mode;
    private Task _loading = Task.CompletedTask;
    private int _session, _pendingSteps, _refreshVersion;
    private System.Windows.Point? _press;
    private ListBox CurrentList => _vm.ActiveTab switch
    {
        PanelTab.Snippets => SnippetList,
        PanelTab.RecentFiles => FileList,
        _ => HistoryList
    };

    public MainPanelWindow(AppServices services, IAppDialogs dialogs)
    {
        _services = services;
        _dialogs = dialogs;
        _vm = new(services);
        InitializeComponent();
        DataContext = _vm;
        _debounce.Tick += (_, _) => Refresh();
        services.HistoryUpdated += OnHistoryUpdated;
        services.TemporaryModeChanged += OnTemporaryChanged;
    }

    public void InitializeClipboardHook()
    {
        if (_source != null) return;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        _source = HwndSource.FromHwnd(handle);
        _source.AddHook(Hook);
        _services.ClipboardMonitor.Start(handle);
    }

    private nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 0x031D) handled = _services.ClipboardMonitor.HandleWndProc(msg);
        return 0;
    }

    protected override void OnClosed(EventArgs e)
    {
        _debounce.Stop();
        _services.HistoryUpdated -= OnHistoryUpdated;
        _services.TemporaryModeChanged -= OnTemporaryChanged;
        _source?.RemoveHook(Hook);
        if (_source != null) _services.ClipboardMonitor.Stop();
        base.OnClosed(e);
    }

    private void OnHistoryUpdated(object? sender, ClipboardItem item) => Dispatcher.InvokeAsync(() =>
    {
        if (IsVisible && _vm.ActiveTab == PanelTab.History && !_vm.IsHoldSessionActive) Refresh(true);
    });

    private void OnTemporaryChanged(object? sender, bool enabled)
    {
        void Apply()
        {
            _vm.ClearHistory();
            _vm.IsTemporaryModeActive = enabled;
            if (IsVisible) Refresh();
        }
        if (Dispatcher.CheckAccess()) Apply();
        else Dispatcher.InvokeAsync(Apply);
    }

    public void ShowAtCursor(nint targetWindowHandle, bool fromHoldSession)
    {
        if (_isDialogOpen) return;
        _session++;
        _pendingSteps = 0;
        _target = targetWindowHandle;
        _vm.ClearHistory();
        _vm.StatusMessage = "";
        _vm.IsHoldSessionActive = fromHoldSession;
        _vm.IsTypeChordActive = false;
        _vm.SearchText = "";
        _vm.SelectedTypeFilter = null;
        _vm.MinCharFilter = _vm.MaxCharFilter = 0;
        _vm.IsCharSliderVisible = false;
        _mode = _services.SettingsStore.Current.MultiPasteMode;
        SwitchTab(PanelTab.History);
        Place(Width);
        Show();
        Activate();
        SearchBox.Focus();
    }

    private void Place(double width)
    {
        var placement = _services.WindowPlacementService.CalculatePanelPlacement(
            width, ActualHeight > 0 ? ActualHeight : 560, 112, _services.SettingsStore.Current.PlacementMode);
        Left = placement.LeftDip;
        Top = placement.TopDip;
    }

    private void SwitchTab(PanelTab tab)
    {
        _vm.ActiveTab = tab;
        _vm.IsTypeChordActive = false;
        if (tab != PanelTab.History) _vm.IsHoldSessionActive = false;
        SetPreview(false);
        HistoryView.Visibility = tab == PanelTab.History ? Visibility.Visible : Visibility.Collapsed;
        SnippetView.Visibility = tab == PanelTab.Snippets ? Visibility.Visible : Visibility.Collapsed;
        RecentView.Visibility = tab == PanelTab.RecentFiles ? Visibility.Visible : Visibility.Collapsed;
        Highlight(Tabs, tab.ToString());
        Refresh();
        if (tab == PanelTab.History) SearchBox.Focus();
        else if (tab == PanelTab.RecentFiles) FileSearch.Focus();
        else SnippetList.Focus();
    }

    private void Highlight(Controls.StackPanel strip, string tag)
    {
        foreach (Button button in strip.Children)
            button.SetResourceReference(ForegroundProperty, Equals(button.Tag, tag) ? "BrushAccentSky" : "BrushTextSecondary");
    }

    private void SetPreview(bool expanded)
    {
        _vm.IsPreviewExpanded = expanded;
        Details.DataContext = expanded ? HistoryList.SelectedItem : null;
        Width = expanded ? 860 : 460;
        if (IsVisible && ActualWidth != Width) Place(Width);
    }

    public void HidePanel()
    {
        _session++;
        _debounce.Stop();
        _vm.IsHoldSessionActive = _vm.IsTypeChordActive = false;
        _press = null;
        Hide();
        Details.DataContext = null;
    }

    private void OnDeactivate(object sender, EventArgs e)
    {
        if (!_isDialogOpen && IsVisible) HidePanel();
    }

    private async Task GuardAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex)
        {
            _vm.StatusMessage = ex.Message;
            if (!IsVisible) System.Windows.MessageBox.Show(ex.Message, "CursorClip");
        }
    }

    private void Refresh(bool preserve = false)
    {
        _debounce.Stop();
        Highlight(Filters, _vm.SelectedTypeFilter?.ToString() ?? "All");
        var version = ++_refreshVersion;
        _loading = GuardAsync(async () =>
        {
            var list = CurrentList;
            var session = _session;
            var selected = preserve ? Selected().Select(i => i.Id).ToHashSet() : null;
            switch (_vm.ActiveTab)
            {
                case PanelTab.History: await _vm.RefreshHistoryAsync(); break;
                case PanelTab.Snippets: await _vm.RefreshSnippetsAsync(); break;
                case PanelTab.RecentFiles: await _vm.RefreshRecentFiles(FileSearch.Text); break;
            }
            if (version != _refreshVersion || session != _session || list != CurrentList || list.Items.Count == 0) return;
            if (selected != null)
                foreach (var row in _vm.HistoryItems.Where(i => selected.Contains(i.Id)))
                    if (!list.SelectedItems.Contains(row)) list.SelectedItems.Add(row);
            if (list.SelectedIndex < 0) Move(list, _pendingSteps);
            _pendingSteps = 0;
        });
    }

    private static void Move(ListBox list, int delta)
    {
        if (list.Items.Count == 0) return;
        var index = Math.Clamp(Math.Max(0, list.SelectedIndex) + delta, 0, list.Items.Count - 1);
        list.SelectedIndex = index;
        list.ScrollIntoView(list.Items[index]);
    }

    public void StepHoldSelection(int delta)
    {
        if (!_vm.IsHoldSessionActive) return;
        if (HistoryList.Items.Count == 0) _pendingSteps += delta;
        else Move(HistoryList, delta);
    }

    public async Task CommitHoldSelectionAsync()
    {
        var session = _session;
        if (!_vm.IsHoldSessionActive) return;
        await _loading;
        if (session != _session || !_vm.IsHoldSessionActive) return;
        if (HistoryList.SelectedItem == null) HidePanel();
        else await GuardAsync(PasteAsync);
    }

    private HistoryItemViewModel[] Selected() => HistoryList.SelectedItems.Cast<HistoryItemViewModel>().ToArray();

    private void OnSelection(object sender, Controls.SelectionChangedEventArgs e)
    {
        Details.DataContext = _vm.IsPreviewExpanded ? HistoryList.SelectedItem : null;
        var items = Selected();
        MultiBar.Visibility = items.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        CountLabel.Text = $"{items.Length} 件選択中 — Enter でまとめて貼り付け";
        Mode.IsEnabled = !items.Any(i => i.IsImage || i.IsFiles);
        UpdateMode();
    }

    private MultiPasteMode EffectiveMode => Mode.IsEnabled ? _mode : MultiPasteMode.SequentialPaste;
    private void UpdateMode() => Mode.Content = EffectiveMode == MultiPasteMode.JoinWithNewLine ? "改行結合" : "連続貼り付け";

    private async Task PasteAsync()
    {
        var target = _target;
        var paste = _services.PasteService;
        switch (CurrentList.SelectedItem)
        {
            case HistoryItemViewModel:
                var items = Selected().Select(i => i.Model).ToArray();
                var mode = EffectiveMode;
                HidePanel();
                if (items.Length == 1) await paste.PasteItemAsync(items[0], target);
                else await paste.PasteMultipleAsync(items, mode, _services.SettingsStore.Current.MultiPasteSeparator, target);
                break;
            case RecentFileEntry file:
                HidePanel();
                await paste.PasteFilesAsync([file.FullPath], target);
                break;
            case SnippetItem snippet:
                if (snippet.ContentType == ClipboardContentType.Image && snippet.ImagePath != null)
                {
                    HidePanel();
                    await paste.PasteImageBytesAsync(await File.ReadAllBytesAsync(snippet.ImagePath), target);
                    return;
                }
                var engine = _services.TemplateEngine;
                var clipboard = snippet.TextContent.Contains("clipboard", StringComparison.OrdinalIgnoreCase)
                    ? System.Windows.Clipboard.GetText() : null;
                var text = engine.HasUserPlaceholders(snippet.TextContent)
                    ? Modal(() => _dialogs.ShowTemplateFillDialog(snippet, clipboard, this))
                    : engine.Render(snippet.TextContent, currentClipboardText: clipboard);
                if (text == null) return;
                HidePanel();
                await paste.PasteTextAsync(text, target);
                break;
        }
    }

    private T Modal<T>(Func<T> action)
    {
        _isDialogOpen = true;
        _vm.IsHoldSessionActive = false;
        try { return action(); }
        finally { _isDialogOpen = false; }
    }

    public async Task OpenInstantEditForLatestAsync(nint targetWindowHandle)
    {
        if (_isDialogOpen) return;
        await GuardAsync(async () =>
        {
            var cutoff = DateTimeOffset.UtcNow.AddMilliseconds(-_services.SettingsStore.Current.DoubleCopyWindowMs);
            for (int attempt = 0; attempt < 6; attempt++)
            {
                var latest = await _services.HistoryRepository.GetLatestAsync();
                if (latest != null && latest.LastUsedAtUtc >= cutoff)
                {
                    await EditAsync(latest, targetWindowHandle);
                    return;
                }
                await Task.Delay(40);
            }
        });
    }

    private async Task EditAsync(ClipboardItem item, nint target)
    {
        if (item.ContentType == ClipboardContentType.Files) return;
        HidePanel();
        _isDialogOpen = true;
        try
        {
            if (item.ContentType == ClipboardContentType.Image && item.ImagePath != null)
            {
                var result = _dialogs.ShowImageEditor(await File.ReadAllBytesAsync(item.ImagePath));
                if (result == null) return;
                if (_vm.IsTemporaryModeActive)
                {
                    var png = result.Format == ImageExportFormat.Png ? result.ImageBytes :
                        _services.ImageProcessingService.Process(result.ImageBytes, new ImageEditRequest()).Bytes;
                    await _services.IngestCapturedPayloadAsync(new CapturedClipboardPayload
                    {
                        ContentType = ClipboardContentType.Image, ImagePngBytes = png,
                        ImageWidth = result.Width, ImageHeight = result.Height, SourceApp = "CursorClip"
                    });
                }
                else await _services.AddDirectImageItemAsync(result.ImageBytes, result.Width, result.Height, result.Format);
                if (result.PasteImmediately) await _services.PasteService.PasteImageBytesAsync(result.ImageBytes, target);
                else await _services.PasteService.CopyImageBytesToClipboardOnlyAsync(result.ImageBytes);
            }
            else if (item.ContentType == ClipboardContentType.Color &&
                     _services.ColorConverter.TryParse(item.ColorHex ?? item.TextContent, out var color))
            {
                await EditColorAsync(color, target);
            }
            else if (_dialogs.ShowTextEditor(item.TextContent) is { } edit)
                await SaveTextAsync(edit.Text, edit.PasteImmediately, target);
        }
        finally { _isDialogOpen = false; }
    }

    private async Task EditColorAsync(ColorValue color, nint target, bool copyOnly = false)
    {
        if (_dialogs.ShowColorEditor(color) is { } result)
            await SaveTextAsync(result.FormattedText, !copyOnly && result.PasteImmediately, target);
    }

    private async Task SaveTextAsync(string text, bool paste, nint target)
    {
        await _services.AddDirectTextItemAsync(text);
        if (paste) await _services.PasteService.PasteTextAsync(text, target);
        else await _services.PasteService.CopyTextToClipboardOnlyAsync(text);
    }

    private async Task CaptureAsync(bool ocr)
    {
        HidePanel();
        _isDialogOpen = true;
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (ocr)
            {
                if (await _dialogs.RunScreenCaptureOcrAsync() is { } result)
                    await SaveTextAsync(result.RecognizedText, false, 0);
            }
            else if (_dialogs.RunScreenEyedropper() is { } color)
                await EditColorAsync(color, 0, true);
        }
        finally { _isDialogOpen = false; }
    }

    private async Task ActionAsync(string action)
    {
        var row = HistoryList.SelectedItem as HistoryItemViewModel;
        switch (action)
        {
            case "Settings":
            case "Manage":
                Modal(() =>
                {
                    if (action == "Settings") _dialogs.ShowSettingsWindow(this);
                    else _dialogs.ShowSnippetManager(this);
                    return true;
                });
                Refresh();
                break;
            case "Temp": _vm.ToggleTemporaryMode(); break;
            case "Slider": _vm.IsCharSliderVisible = !_vm.IsCharSliderVisible; break;
            case "Mode":
                _mode = _mode == MultiPasteMode.JoinWithNewLine ? MultiPasteMode.SequentialPaste : MultiPasteMode.JoinWithNewLine;
                UpdateMode();
                break;
            case "Ocr": await CaptureAsync(true); break;
            case "Color": await CaptureAsync(false); break;
            case "Preview": SetPreview(!_vm.IsPreviewExpanded); break;
            case "Edit" when row != null: await EditAsync(row.Model, _target); break;
            case "Pin" when row != null:
                await _vm.TogglePinAsync(row);
                Refresh(true);
                break;
            case "Delete":
                foreach (var item in Selected()) await _vm.DeleteAsync(item);
                Refresh();
                break;
            case "Browser" when Uri.TryCreate(row?.Url, UriKind.Absolute, out var url) && url.Scheme is "http" or "https":
                HidePanel();
                Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
                break;
        }
    }

    private async void OnAction(object sender, RoutedEventArgs e) =>
        await GuardAsync(() => ActionAsync((string)((Button)sender).Tag));

    private void OnTab(object sender, RoutedEventArgs e) => SwitchTab(Enum.Parse<PanelTab>((string)((Button)sender).Tag));

    private void OnFolder(object sender, RoutedEventArgs e)
    {
        _vm.SelectedSnippetFolderId = ((Button)sender).Tag as string;
        Refresh();
    }

    private void OnFilter(object sender, RoutedEventArgs e) =>
        Filter(Enum.TryParse<ClipboardContentType>((string)((Button)sender).Tag, out var type) ? type : null);

    private void Filter(ClipboardContentType? type)
    {
        _vm.SelectedTypeFilter = type;
        Refresh();
    }

    private void OnSearch(object sender, Controls.TextChangedEventArgs e)
    {
        if (!IsVisible) return;
        _debounce.Stop();
        _debounce.Start();
    }

    private void OnSlider(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsVisible) return;
        _debounce.Stop();
        _debounce.Start();
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        var ctrl = modifiers == ModifierKeys.Control;
        var search = SearchBox.IsKeyboardFocusWithin || FileSearch.IsKeyboardFocusWithin;
        var history = _vm.ActiveTab == PanelTab.History;
        e.Handled = true;
        if (key == Key.Escape) HidePanel();
        else if (_vm.IsTypeChordActive)
        {
            _vm.IsTypeChordActive = false;
            switch (key)
            {
                case Key.I: Filter(ClipboardContentType.Image); break;
                case Key.U: Filter(ClipboardContentType.Url); break;
                case Key.C: Filter(ClipboardContentType.Color); break;
                case Key.F: Filter(ClipboardContentType.Files); break;
                case Key.T: Filter(ClipboardContentType.Text); break;
                case Key.A: Filter(null); break;
            }
        }
        else if (ctrl && key is >= Key.D1 and <= Key.D3) SwitchTab((PanelTab)(key - Key.D1));
        else if (key == Key.T && (ctrl || modifiers == ModifierKeys.Alt))
        {
            if (!history) SwitchTab(PanelTab.History);
            _vm.IsTypeChordActive = true;
        }
        else if (key == Key.Enter)
        {
            var session = _session;
            if (_debounce.IsEnabled) Refresh();
            await _loading;
            if (session == _session && IsVisible) await GuardAsync(PasteAsync);
        }
        else if (search && key is Key.Up or Key.Down) Move(CurrentList, key == Key.Down ? 1 : -1);
        else if (history && key == Key.Space && (ctrl || !search || SearchBox.Text.Length == 0))
            SetPreview(!_vm.IsPreviewExpanded);
        else if (modifiers == ModifierKeys.Alt || (!search && modifiers == ModifierKeys.None))
        {
            var action = key switch
            {
                Key.S => "Ocr",
                Key.C => "Color",
                Key.P when history => "Pin",
                Key.E when history => "Edit",
                Key.R when history => "Browser",
                Key.Delete when history && !search => "Delete",
                _ => null
            };
            if (action == null) e.Handled = false;
            else await GuardAsync(() => ActionAsync(action));
        }
        else e.Handled = false;
    }

    private void OnTyping(object sender, TextCompositionEventArgs e)
    {
        if (e.Text.Length == 0 || e.Text.Any(char.IsControl)) return;
        e.Handled = true;
        SearchBox.Focus();
        var end = SearchBox.SelectionStart + e.Text.Length;
        SearchBox.SelectedText = e.Text;
        SearchBox.Select(end, 0);
    }

    private static object? Hit(ListBox list, MouseButtonEventArgs e) =>
        list.InputHitTest(e.GetPosition(list)) is DependencyObject source &&
        Controls.ItemsControl.ContainerFromElement(list, source) is Controls.ListBoxItem container
            ? container.DataContext : null;

    private async void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && Hit(HistoryList, e) != null)
            await GuardAsync(PasteAsync);
    }

    private async void OnRelease(object sender, MouseButtonEventArgs e)
    {
        var list = (ListBox)sender;
        if (list == FileList && _press == null) return;
        _press = null;
        if (Hit(list, e) is { } item && Equals(item, list.SelectedItem))
            await GuardAsync(PasteAsync);
    }

    private void OnPress(object sender, MouseButtonEventArgs e) =>
        _press = Hit(FileList, e) is RecentFileEntry ? e.GetPosition(this) : null;

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (_press is not { } start || e.LeftButton != MouseButtonState.Pressed ||
            FileList.SelectedItem is not RecentFileEntry entry) return;
        var distance = e.GetPosition(this) - start;
        if (Math.Abs(distance.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(distance.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _press = null;
        System.Windows.DragDrop.DoDragDrop(this,
            new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, new[] { entry.FullPath }),
            System.Windows.DragDropEffects.Copy);
    }
}
