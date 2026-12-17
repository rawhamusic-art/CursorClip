using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CursorClip.App.Services;
using Microsoft.Web.WebView2.Core;
using Forms = System.Windows.Forms;

namespace CursorClip.App.WebHost;

public partial class LiquidGlassPanelWindow : Window, Forms.IWin32Window
{
    private const string AppHost = "app.cursorclip.local";
    internal static string UiDirectory => Path.Combine(AppContext.BaseDirectory, "ui-dist");
    private readonly AppServices _services;
    private HwndSource? _source;
    private Task? _prewarm;
    private bool _isModalOrOverlayActive;
    private bool _closed;
    private bool _ready;
    private int _document;
    private System.Windows.Size _requestedSize;

    public WebHostBridge Bridge { get; }
    public nint TargetWindowHandle { get; private set; }
    nint Forms.IWin32Window.Handle => new WindowInteropHelper(this).Handle;

    public LiquidGlassPanelWindow(AppServices services)
    {
        _services = services;
        Bridge = new WebHostBridge(services, this);
        InitializeComponent();
        _requestedSize = new(Width, Height);
        Deactivated += (_, _) =>
        {
            if (IsVisible && !_isModalOrOverlayActive) HidePanel();
        };
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(hwnd);
        _source.CompositionTarget.BackgroundColor = Colors.Transparent;

        // Unsupported attributes return a failing HRESULT on earlier Windows builds.
        void Set(int attribute, int value) => _ = DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int));
        Set(20, 0); // DWMWA_USE_IMMERSIVE_DARK_MODE (0 = Light Crystal Acrylic default)
        Set(33, 2); // DWMWCP_ROUND
        Set(34, unchecked((int)0xFFFFFFFE)); // DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE (prevents double-corner border)
        Set(38, 3); // DWMSBT_TRANSIENTWINDOW
        _source.AddHook(WndProc);
        _services.ClipboardMonitor.Start(hwnd);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 0x031D) handled = _services.ClipboardMonitor.HandleWndProc(msg);
        return 0;
    }

    public Task PrewarmAsync(string? devServerUrl = null) =>
        _prewarm ??= InitializeWebViewAsync(devServerUrl);

    private async Task InitializeWebViewAsync(string? devServerUrl)
    {
        new WindowInteropHelper(this).EnsureHandle();
        var start = new Uri(devServerUrl ?? $"https://{AppHost}/index.html", UriKind.Absolute);
        if (devServerUrl != null && (start.Scheme is not ("http" or "https") || !start.IsLoopback))
            throw new ArgumentException("--dev-url にはローカル開発サーバーの URL を指定してください。");
        if (devServerUrl == null && !File.Exists(Path.Combine(UiDirectory, "index.html")))
            throw new FileNotFoundException("ui-dist/index.html がありません。CursorClip.Ui をビルドしてからアプリを再ビルドしてください。");

        // EnsureHandle alone leaves the child's HwndHost unattached. Realize it once
        // off screen without taking focus, then let WebView2 initialize while hidden.
        Left = Top = -32000;
        ShowActivated = false;
        Show();
        Hide();
        ShowActivated = true;

        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(_services.Paths.RootDir, "WebView2"));
        await WebView.EnsureCoreWebView2Async(env);
        var core = WebView.CoreWebView2;
        void Map(string host, string path) => core.SetVirtualHostNameToFolderMapping(
            host, path, CoreWebView2HostResourceAccessKind.Allow);
        if (Directory.Exists(UiDirectory)) Map(AppHost, UiDirectory);
        Map("blobs.cursorclip.local", _services.Paths.BlobsDir);
        Map("favicons.cursorclip.local", _services.Paths.FaviconsDir);
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreDevToolsEnabled = devServerUrl != null;
        core.Settings.AreBrowserAcceleratorKeysEnabled = devServerUrl != null;

        // Only the configured top-level UI may invoke native RPC or receive clipboard data.
        bool Trusted(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out var u)
            && u.Scheme == start.Scheme && u.IdnHost == start.IdnHost && u.Port == start.Port;
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        core.NavigationStarting += (_, args) =>
        {
            if (!Trusted(args.Uri))
            {
                args.Cancel = true;
                return;
            }
            _ready = false;
            _document++;
        };
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.NavigationCompleted += (_, args) =>
        {
            if (args.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
            _ready = args.IsSuccess && Trusted(core.Source);
            if (_ready) loaded.TrySetResult();
            else loaded.TrySetException(new InvalidOperationException($"UI の読み込みに失敗しました ({args.WebErrorStatus})。"));
        };
        core.WebMessageReceived += (_, args) =>
        {
            if (!Trusted(args.Source)) return;
            var request = args.WebMessageAsJson;
            var document = _document;
            // A native modal dialog must not start a nested loop inside a WebView2 callback.
            Dispatcher.InvokeAsync(async () =>
            {
                if (_closed || document != _document) return;
                var reply = await Bridge.HandleMessageAsync(request);
                if (!_closed && document == _document) Post(reply);
            });
        };
        core.Navigate(start.AbsoluteUri);
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private void Post(string json)
    {
        if (_closed) return;
        try { WebView.CoreWebView2?.PostWebMessageAsJson(json); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            Trace.TraceWarning("WebView2 message failed: {0}", ex.Message);
        }
    }

    public void PushEvent(string eventName, object? payload = null)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => PushEvent(eventName, payload));
            return;
        }
        if (_ready) Post(JsonSerializer.Serialize(new { @event = eventName, payload = payload ?? new { } }, WebHostBridge.Json));
    }

    public void ShowAtCursor(nint targetWindowHandle, bool fromHoldSession, string? initialTab = null, string? openModal = null)
    {
        if (_isModalOrOverlayActive || _closed) return;
        if (targetWindowHandle != _source?.Handle) TargetWindowHandle = targetWindowHandle;
        var targetSize = openModal switch
        {
            "settings" => new System.Windows.Size(740, 580),
            "snippets" => new System.Windows.Size(840, 580),
            _ => new System.Windows.Size(360, 520)
        };
        _requestedSize = targetSize;
        var place = _services.WindowPlacementService.CalculatePanelPlacement(
            targetSize.Width, targetSize.Height, 96, _services.SettingsStore.Current.PlacementMode);
        Left = place.LeftDip;
        Top = place.TopDip;
        ResizePanel(targetSize.Width, targetSize.Height);
        PushEvent("panel:show", new
        {
            fromHoldSession,
            isTemporaryMode = _services.HistoryRepository.IsTemporaryModeActive,
            initialTab = initialTab ?? "history",
            openModal
        });
        ShowAndFocus();
    }

    private void ShowAndFocus()
    {
        Show();
        // A controller created while hidden can retain its default viewport
        // if the page's initial size is identical to the WPF layout.
        WebView.UpdateWindowPos();
        Activate();
        WebView.Focus();
    }

    public void ResizePanel(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            throw new ArgumentException("パネルの幅と高さには正の数値を指定してください。");
        _requestedSize = new(width, height);
        var area = Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        const int margin = 8;
        double x = area.Left / dpi.DpiScaleX + margin, y = area.Top / dpi.DpiScaleY + margin;
        double w = Math.Max(1, area.Width / dpi.DpiScaleX - 2 * margin);
        double h = Math.Max(1, area.Height / dpi.DpiScaleY - 2 * margin);
        Width = Math.Min(width, w);
        Height = Math.Min(height, h);
        Left = Math.Clamp(double.IsFinite(Left) ? Left : x, x, x + (w - Width));
        Top = Math.Clamp(double.IsFinite(Top) ? Top : y, y, y + (h - Height));
    }

    public void StepHoldSelection(int delta)
    {
        if (IsVisible && !_isModalOrOverlayActive) PushEvent("panel:holdStep", new { delta });
    }

    public void CommitHoldSelection()
    {
        if (IsVisible && !_isModalOrOverlayActive) PushEvent("panel:holdCommit");
    }

    public void CancelHoldSession()
    {
        if (IsVisible && !_isModalOrOverlayActive) PushEvent("panel:holdCancel");
    }

    public Task OpenInstantEditForLatestAsync(nint targetWindowHandle) =>
        OpenInstantEditForLatestAsync(targetWindowHandle, DateTimeOffset.MinValue);

    internal async Task OpenInstantEditForLatestAsync(nint targetWindowHandle, DateTimeOffset cutoff)
    {
        if (_isModalOrOverlayActive) return;
        // The global keyboard hook can fire before WM_CLIPBOARDUPDATE has been ingested.
        var latest = await _services.HistoryRepository.GetLatestAsync();
        for (int i = 0; i < 5 && (latest == null || latest.LastUsedAtUtc < cutoff); i++)
        {
            await Task.Delay(40);
            if (_closed || _isModalOrOverlayActive) return;
            latest = await _services.HistoryRepository.GetLatestAsync();
        }
        if (latest == null || latest.LastUsedAtUtc < cutoff || _closed || _isModalOrOverlayActive) return;
        ShowAtCursor(targetWindowHandle, false);
        PushEvent("panel:openInstantEdit", new { item = Bridge.ItemDto(latest) });
    }

    public void HidePanel()
    {
        if (_closed) return;
        _services.GlobalInputService.CancelHoldSession();
        Hide();
    }

    internal async Task<T> RunModalAsync<T>(Func<Task<T>> action, bool overlay = false)
    {
        if (_isModalOrOverlayActive) throw new InvalidOperationException("ダイアログを表示中です。");
        _isModalOrOverlayActive = true;
        var restore = overlay && IsVisible;
        try
        {
            if (restore)
            {
                HidePanel();
                // FrozenScreen captures in the overlay constructor. Wait for the panel to leave the desktop.
                _ = DwmFlush();
            }
            return await action();
        }
        finally
        {
            _isModalOrOverlayActive = false;
            if (restore && !_closed) ShowAndFocus();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        // Keep the tray host alive on Alt+F4. Explicit WPF shutdown ignores cancellation.
        e.Cancel = true;
        HidePanel();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _ready = false;
        _source?.RemoveHook(WndProc);
        _services.ClipboardMonitor.Stop();
        Bridge.ClearTemporaryImages();
        WebView.Dispose();
        base.OnClosed(e);
    }
}
