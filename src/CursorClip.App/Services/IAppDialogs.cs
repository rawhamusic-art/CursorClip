using System.Windows;
using CursorClip.Core.Models;

namespace CursorClip.App.Services;

public sealed record TextEditDialogResult(string Text, bool PasteImmediately);

public sealed record ImageEditDialogResult(
    byte[] ImageBytes,
    int Width,
    int Height,
    ImageExportFormat Format,
    bool PasteImmediately);

public sealed record ColorEditDialogResult(
    ColorValue Color,
    ColorFormatKind Format,
    string FormattedText,
    bool PasteImmediately);

public sealed record ScreenOcrCaptureResult(string RecognizedText, byte[] CapturedPngBytes);

public interface IAppDialogs
{
    TextEditDialogResult? ShowTextEditor(string initialText, string title = "テキストを編集", Window? owner = null);
    ImageEditDialogResult? ShowImageEditor(byte[] sourceImageBytes, Window? owner = null);
    ColorEditDialogResult? ShowColorEditor(ColorValue initialColor, Window? owner = null);
    string? ShowTemplateFillDialog(SnippetItem snippet, string? currentClipboardText = null, Window? owner = null);
    Task<ScreenOcrCaptureResult?> RunScreenCaptureOcrAsync(Window? owner = null);
    ColorValue? RunScreenEyedropper(Window? owner = null);
    void ShowSettingsWindow(Window? owner = null);
    void ShowSnippetManager(Window? owner = null);
}
