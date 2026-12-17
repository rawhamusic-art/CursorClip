using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace CursorClip.App.Tray;

public sealed class TrayIconManager : IDisposable
{
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem temporary = new("一時履歴モード（画面共有用）") { CheckOnClick = true };
    private readonly NotifyIcon icon;
    private readonly Icon? customIcon;
    private bool disposed;

    public TrayIconManager(Action onOpenPanel, Action<bool> onToggleTemporaryMode, Action onScreenOcr,
        Action onEyedropper, Action onOpenSnippets, Action onOpenSettings, Action onExit)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "assets", "icon.ico");
        if (File.Exists(path)) customIcon = new Icon(path);

        void Add(string label, Action invoke) => menu.Items.Add(label, null, (_, _) => invoke());
        Add("パネルを開く", onOpenPanel);
        menu.Items.Add(temporary);
        temporary.Click += (_, _) =>
        {
            UpdateTemporaryModeState(temporary.Checked);
            onToggleTemporaryMode(temporary.Checked);
        };
        menu.Items.Add(new ToolStripSeparator());
        Add("画面キャプチャ OCR", onScreenOcr);
        Add("画面スポイト", onEyedropper);
        Add("スニペット管理...", onOpenSnippets);
        Add("設定...", onOpenSettings);
        menu.Items.Add(new ToolStripSeparator());
        Add("終了", onExit);

        icon = new NotifyIcon
        {
            Icon = customIcon ?? SystemIcons.Application,
            ContextMenuStrip = menu,
            Text = "CursorClip"
        };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) onOpenPanel();
        };
        icon.Visible = true;
    }

    public void UpdateTemporaryModeState(bool isActive)
    {
        temporary.Checked = isActive;
        icon.Text = isActive ? "CursorClip [一時履歴モード中]" : "CursorClip";
    }

    public void ShowBalloon(string title, string text) =>
        icon.ShowBalloonTip(3000, title, text, ToolTipIcon.Info);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        icon.Visible = false;
        icon.Dispose();
        menu.Dispose();
        customIcon?.Dispose();
    }
}
