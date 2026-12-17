using System.Windows;
using CursorClip.App.Editors;
using CursorClip.App.Overlays;
using CursorClip.App.Settings;
using CursorClip.Core.Models;

namespace CursorClip.App.Services;

public sealed class AppDialogs(AppServices services) : IAppDialogs
{
    private static void AttachOwner(Window dialog, Window? owner)
    {
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }

    public TextEditDialogResult? ShowTextEditor(string initialText, string title = "テキストを編集", Window? owner = null)
    {
        var dialog = new TextEditorDialog(initialText, title);
        AttachOwner(dialog, owner);
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public ImageEditDialogResult? ShowImageEditor(byte[] sourceImageBytes, Window? owner = null)
    {
        var dialog = new ImageEditorWindow(sourceImageBytes, services.ImageProcessingService);
        AttachOwner(dialog, owner);
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public ColorEditDialogResult? ShowColorEditor(ColorValue initialColor, Window? owner = null)
    {
        var dialog = new ColorEditorDialog(initialColor, services.ColorConverter);
        AttachOwner(dialog, owner);
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public string? ShowTemplateFillDialog(SnippetItem snippet, string? currentClipboardText = null, Window? owner = null)
    {
        var dialog = new TemplateFillDialog(snippet, services.TemplateEngine, currentClipboardText);
        AttachOwner(dialog, owner);
        return dialog.ShowDialog() == true ? dialog.RenderedText : null;
    }

    public async Task<ScreenOcrCaptureResult?> RunScreenCaptureOcrAsync(Window? owner = null)
    {
        var overlay = new ScreenSnipOverlayWindow(services.ScreenCaptureService);
        if (overlay.ShowDialog() != true || overlay.CapturedRegion is not { PngBytes.Length: > 0 } capture)
        {
            return null;
        }

        var ocr = await services.OcrService.RecognizeAsync(capture.PngBytes);
        return new ScreenOcrCaptureResult(ocr.Succeeded ? ocr.Text : string.Empty, capture.PngBytes);
    }

    public ColorValue? RunScreenEyedropper(Window? owner = null)
    {
        var overlay = new EyedropperOverlayWindow(services.ScreenCaptureService, services.ColorConverter);
        return overlay.ShowDialog() == true ? overlay.PickedColor : null;
    }

    public void ShowSettingsWindow(Window? owner = null)
    {
        var window = new SettingsWindow(services);
        AttachOwner(window, owner);
        window.ShowDialog();
    }

    public void ShowSnippetManager(Window? owner = null)
    {
        var window = new SnippetManagerDialog(services);
        AttachOwner(window, owner);
        window.ShowDialog();
    }
}
