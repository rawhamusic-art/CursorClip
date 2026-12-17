using System.Text.RegularExpressions;
using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using SkiaSharp;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace CursorClip.Platform.Ocr;

public sealed partial class WindowsOcrService : IOcrService
{
    // Windows.Media.Ocr inserts ASCII spaces between Japanese/CJK characters.
    // Collapse spaces adjacent to CJK/full-width characters while preserving English word spacing.
    [GeneratedRegex(@"(?<=[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}\p{IsCJKSymbolsandPunctuation}\p{IsHalfwidthandFullwidthForms}¥￥、。「」『』（）【】：；！？ー〜])[ \t]+|[ \t]+(?=[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}\p{IsCJKSymbolsandPunctuation}\p{IsHalfwidthandFullwidthForms}¥￥、。「」『』（）【】：；！？ー〜])")]
    private static partial Regex CjkAdjacentSpaceRegex();

    [GeneratedRegex(@"(?<=[¥￥:：])[ \t]+(?=[0-9])")]
    private static partial Regex CurrencyDigitSpaceRegex();

    public static string NormalizeOcrText(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        var lines = raw.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = CjkAdjacentSpaceRegex().Replace(lines[i], "");
            line = CurrencyDigitSpaceRegex().Replace(line, "");
            lines[i] = line.Trim();
        }
        return string.Join("\n", lines);
    }

    private static OcrEngine? CreateEngine()
    {
        try
        {
            // Prefer Japanese recognizer when installed (recognizes both Japanese and English cleanly).
            return OcrEngine.TryCreateFromLanguage(new Language("ja"))
                ?? OcrEngine.TryCreateFromUserProfileLanguages()
                ?? OcrEngine.TryCreateFromLanguage(new Language("en-US"))
                ?? OcrEngine.AvailableRecognizerLanguages.Select(OcrEngine.TryCreateFromLanguage)
                    .FirstOrDefault(engine => engine != null);
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// Preprocesses screenshots for Windows.Media.Ocr:
    /// 1) Upscales small UI snips (2x-3x) so small fonts reach ~200-300 DPI equivalent.
    /// 2) Adds quiet margin padding around cropped edges.
    /// 3) Auto-inverts dark-mode screenshots to black-on-white with mild contrast boost.
    /// </summary>
    public static byte[] PreprocessForOcr(byte[] imageBytes)
    {
        using var src = SKBitmap.Decode(imageBytes);
        if (src == null || src.Width <= 0 || src.Height <= 0) return imageBytes;

        // Sample luminance to detect dark-background UI captures
        double lumSum = 0;
        int samples = 0;
        int stepX = Math.Max(1, src.Width / 24);
        int stepY = Math.Max(1, src.Height / 24);
        for (int y = 0; y < src.Height; y += stepY)
        for (int x = 0; x < src.Width; x += stepX)
        {
            var px = src.GetPixel(x, y);
            lumSum += 0.299 * px.Red + 0.587 * px.Green + 0.114 * px.Blue;
            samples++;
        }
        bool isDarkBg = samples > 0 && (lumSum / samples) < 126.0;

        int maxDim = (int)Math.Min(OcrEngine.MaxImageDimension, 4096u);
        float scale = Math.Max(src.Width, src.Height) < 900 ? 3.0f
                    : Math.Max(src.Width, src.Height) < 1600 ? 2.0f
                    : 1.0f;
        const int pad = 24;
        if (src.Width * scale + pad * 2 > maxDim || src.Height * scale + pad * 2 > maxDim)
        {
            scale = Math.Min((maxDim - pad * 2f) / src.Width, (maxDim - pad * 2f) / src.Height);
            scale = Math.Max(1.0f, scale);
        }

        int outW = Math.Max(1, (int)Math.Round(src.Width * scale) + pad * 2);
        int outH = Math.Max(1, (int)Math.Round(src.Height * scale) + pad * 2);

        using var dst = new SKBitmap(outW, outH, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.White);

        // Grayscale + mild contrast boost (+ invert when dark background)
        const float c = 1.25f;
        const float t = (1f - c) * 0.5f;
        float[] matrix = isDarkBg
            ? [
                -0.299f * c, -0.587f * c, -0.114f * c, 0, c + t,
                -0.299f * c, -0.587f * c, -0.114f * c, 0, c + t,
                -0.299f * c, -0.587f * c, -0.114f * c, 0, c + t,
                0, 0, 0, 1, 0
              ]
            : [
                0.299f * c, 0.587f * c, 0.114f * c, 0, t,
                0.299f * c, 0.587f * c, 0.114f * c, 0, t,
                0.299f * c, 0.587f * c, 0.114f * c, 0, t,
                0, 0, 0, 1, 0
              ];

        using var colorFilter = SKColorFilter.CreateColorMatrix(matrix);
        using var paint = new SKPaint
        {
            IsAntialias = true,
            ColorFilter = colorFilter
        };
        using var srcImage = SKImage.FromBitmap(src);
        canvas.DrawImage(srcImage, new SKRect(pad, pad, outW - pad, outH - pad),
            new SKSamplingOptions(SKCubicResampler.Mitchell), paint);

        using var img = SKImage.FromBitmap(dst);
        using var encoded = img.Encode(SKEncodedImageFormat.Png, 100);
        return encoded?.ToArray() ?? imageBytes;
    }

    public bool IsSupported => CreateEngine() != null;

    public async Task<Core.Models.OcrResult> RecognizeFileAsync(string imagePath, CancellationToken ct = default)
    {
        try
        {
            return await RecognizeAsync(await File.ReadAllBytesAsync(imagePath, ct), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new("", null, false, string.IsNullOrWhiteSpace(e.Message) ? $"OCR failed (0x{e.HResult:X8})." : e.Message);
        }
    }

    public async Task<Core.Models.OcrResult> RecognizeAsync(byte[] imageBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var engine = CreateEngine();
        if (engine == null) return new("", null, false, "No OCR language available.");
        try
        {
            var prepared = PreprocessForOcr(imageBytes);
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(prepared);
                await writer.StoreAsync().AsTask(ct);
                writer.DetachStream();
            }
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(ct);
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied).AsTask(ct);
            var result = await engine.RecognizeAsync(bitmap).AsTask(ct);
            var rawText = string.Join("\n", result.Lines.Select(line => line.Text));
            return new(NormalizeOcrText(rawText),
                engine.RecognizerLanguage.LanguageTag, true);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new("", null, false, string.IsNullOrWhiteSpace(e.Message) ? $"OCR failed (0x{e.HResult:X8})." : e.Message);
        }
    }
}
