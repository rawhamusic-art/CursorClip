using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using CursorClip.App.Services;
using CursorClip.App.Tray;
using CursorClip.App.WebHost;
using CursorClip.Core.Models;
using MessageBox = System.Windows.MessageBox;

namespace CursorClip.App;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private AppServices? _services;
    private LiquidGlassPanelWindow? _panel;
    private TrayIconManager? _tray;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var isSmokeTest = e.Args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));
        var showImmediately = e.Args.Any(a => string.Equals(a, "--show", StringComparison.OrdinalIgnoreCase));
        string? customDataDir = null;
        string? devUrl = null;
        for (var i = 0; i < e.Args.Length - 1; i++)
        {
            if (string.Equals(e.Args[i], "--data-dir", StringComparison.OrdinalIgnoreCase))
            {
                customDataDir = e.Args[++i];
            }
            else if (string.Equals(e.Args[i], "--dev-url", StringComparison.OrdinalIgnoreCase))
            {
                devUrl = e.Args[++i];
            }
        }

        if (!isSmokeTest)
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: true, name: @"Local\CursorClip_SingleInstance_v1", out var createdNew);
            if (!createdNew)
            {
                MessageBox.Show("CursorClip はすでにシステムトレイで起動しています。", "CursorClip", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }
        }

        try
        {
            _services = await AppServices.CreateAndInitializeAsync(customDataDir);
            _panel = new LiquidGlassPanelWindow(_services);
            MainWindow = _panel;

            if (isSmokeTest && devUrl == null && !File.Exists(Path.Combine(LiquidGlassPanelWindow.UiDirectory, "index.html")))
                new WindowInteropHelper(_panel).EnsureHandle();
            else
                await _panel.PrewarmAsync(devUrl).WaitAsync(TimeSpan.FromSeconds(30));

            _tray = new TrayIconManager(
                onOpenPanel: () => Dispatcher.BeginInvoke(() => OpenPanel()),
                onToggleTemporaryMode: enabled => Dispatcher.BeginInvoke(() => RunActionAsync(() => _panel.Bridge.SetTemporaryModeAsync(enabled))),
                onScreenOcr: () => Dispatcher.BeginInvoke(() => RunActionAsync(RunTrayOcrAsync)),
                onEyedropper: () => Dispatcher.BeginInvoke(() => RunActionAsync(RunTrayEyedropperAsync)),
                onOpenSnippets: () => Dispatcher.BeginInvoke(() => OpenPanel("snippets")),
                onOpenSettings: () => Dispatcher.BeginInvoke(() => OpenPanel("settings")),
                onExit: () => Dispatcher.BeginInvoke(() => Shutdown()));

            if (isSmokeTest)
            {
                var response = await _panel.Bridge.HandleMessageAsync("""{"id":"smoke","method":"history.stats"}""");
                using var doc = JsonDocument.Parse(response);
                if (!doc.RootElement.GetProperty("ok").GetBoolean()
                    || doc.RootElement.GetProperty("result").GetProperty("databasePath").GetString() != _services.Paths.DatabasePath)
                    throw new InvalidDataException(response);
                Shutdown(0);
                return;
            }

            _services.HistoryUpdated += (_, item) => Dispatcher.InvokeAsync(() => _panel.Bridge.PushHistoryUpdated(item));
            _services.TemporaryModeChanged += (_, enabled) => Dispatcher.BeginInvoke(() =>
            {
                _tray.UpdateTemporaryModeState(enabled);
                _panel.PushEvent("tempMode:changed", new { enabled });
            });
            _services.RecentFilesService.FilesChanged += (_, _) => _panel.PushEvent("recentFiles:changed");
            _services.SettingsStore.SettingsChanged += (_, settings) => _panel.PushEvent("settings:changed", settings);

            _services.ClipboardMonitor.ClipboardCaptured += async (_, payload) =>
            {
                try
                {
                    await _panel.Bridge.IngestAsync(payload);
                }
                catch
                {
                    // Background ingestion must never disrupt user clipboard flow.
                }
            };

            _services.GlobalInputService.HotkeyPressed += (_, _) =>
            {
                var target = _services.PasteService.CaptureCurrentForegroundWindow();
                var isHoldSession = _services.GlobalInputService.IsHoldSessionActive;
                Dispatcher.BeginInvoke(() =>
                {
                    if (_panel == null || _services == null) return;
                    if (_panel.IsVisible)
                    {
                        _services.GlobalInputService.CancelHoldSession();
                        _panel.HidePanel();
                    }
                    else
                    {
                        _panel.ShowAtCursor(target, fromHoldSession: isHoldSession);
                    }
                });
            };

            _services.GlobalInputService.HoldCycleStepped += (_, args) =>
            {
                Dispatcher.BeginInvoke(() => _panel?.StepHoldSelection(args.Delta));
            };

            _services.GlobalInputService.HoldModifierReleased += (_, _) =>
            {
                Dispatcher.BeginInvoke(() => _panel.CommitHoldSelection());
            };

            _services.GlobalInputService.HoldSessionCancelled += (_, _) =>
            {
                Dispatcher.BeginInvoke(() => _panel?.CancelHoldSession());
            };

            _services.GlobalInputService.DoubleCopyDetected += (_, _) =>
            {
                var target = _services.PasteService.CaptureCurrentForegroundWindow();
                var cutoff = DateTimeOffset.UtcNow.AddMilliseconds(-_services.SettingsStore.Current.DoubleCopyWindowMs);
                Dispatcher.BeginInvoke(() => RunActionAsync(() => _panel.OpenInstantEditForLatestAsync(target, cutoff)));
            };

            _services.GlobalInputService.Start(_services.SettingsStore.Current);
            WriteStartupReadySignal(_services.Paths.StartupReadyPath);

            if (showImmediately)
            {
                OpenPanel();
            }
            else if (!string.IsNullOrEmpty(_services.SettingsRecoveryBackupPath))
            {
                _tray.ShowBalloon("CursorClip 設定を復元しました", "破損した settings.json を退避し、既定設定で起動しました。");
            }
            else
            {
                var label = _services.SettingsStore.Current.OpenPanelHotkey.DisplayLabel;
                _tray.ShowBalloon("CursorClip 常駐開始", $"{label} でカーソル位置に履歴パネルを表示します。");
            }
        }
        catch (Exception ex)
        {
            if (isSmokeTest)
            {
                Console.Error.WriteLine(ex.ToString());
                Shutdown(1);
                return;
            }
            MessageBox.Show($"CursorClip の起動に失敗しました:\n{ex.Message}", "CursorClip", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OpenPanel(string? modal = null)
    {
        if (_services == null || _panel == null) return;
        var target = _services.PasteService.CaptureCurrentForegroundWindow();
        _panel.ShowAtCursor(target, fromHoldSession: false, openModal: modal);
    }

    private async Task RunActionAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { _tray?.ShowBalloon("CursorClip", ex.Message); }
    }

    private async Task RunTrayOcrAsync()
    {
        if (_panel == null || await _panel.Bridge.ScreenOcrAsync() is not { } result) return;
        if (result.Item != null)
            _tray?.ShowBalloon("画面 OCR 完了", "認識テキストをクリップボードへコピーしました。");
        else
            _tray?.ShowBalloon("画面 OCR", "文字を認識できませんでした。");
    }

    private async Task RunTrayEyedropperAsync()
    {
        if (_services == null || _panel == null || await _panel.Bridge.EyedropperAsync() is not { } color) return;
        var formatted = _services.ColorConverter.Format(color, ColorFormatKind.Hex);
        await _services.AddDirectTextItemAsync(formatted, "CursorClip スポイト");
        await _services.PasteService.CopyTextToClipboardOnlyAsync(formatted);
    }

    private static void WriteStartupReadySignal(string readyPath)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                pid = Environment.ProcessId,
                startedAtUtc = DateTimeOffset.UtcNow
            });
            var temp = $"{readyPath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, payload, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temp, readyPath, overwrite: true);
        }
        catch { /* Best-effort readiness signal */ }
    }

    private static void ClearStartupReadySignal(string? readyPath)
    {
        if (string.IsNullOrEmpty(readyPath)) return;
        try
        {
            if (File.Exists(readyPath))
                File.Delete(readyPath);
        }
        catch { /* Best-effort cleanup */ }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ClearStartupReadySignal(_services?.Paths.StartupReadyPath);
        _tray?.Dispose();
        _services?.Dispose();
        if (_singleInstanceMutex != null)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            _singleInstanceMutex.Dispose();
        }
        base.OnExit(e);
    }
}
