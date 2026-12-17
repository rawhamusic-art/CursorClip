using CursorClip.Core.Models;
using CursorClip.Platform.Files;
using CursorClip.Platform.Imaging;
using CursorClip.Platform.Input;
using CursorClip.Platform.Network;
using CursorClip.Platform.Ocr;
using SkiaSharp;
using Xunit;

namespace CursorClip.Platform.Tests;

public sealed class MediaAndDiscoveryTests
{
    private readonly SkiaImageProcessingService images = new();

    private static byte[] Image(bool text = false)
    {
        using var bitmap = new SKBitmap(480, 240);
        if (text)
        {
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            using var font = new SKFont(SKTypeface.FromFamilyName("Yu Gothic UI"), 40);
            canvas.DrawText("TEST 123456789", 25, 90, SKTextAlign.Left, font, paint);
            canvas.DrawText("CursorClip 2026", 25, 155, SKTextAlign.Left, font, paint);
        }
        else
        {
            var random = new Random(42);
            bitmap.Pixels = Enumerable.Range(0, 480 * 240)
                .Select(_ => new SKColor((uint)random.Next(1 << 24) | 0xff000000)).ToArray();
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public void CropAndResize()
    {
        var input = Image();
        Assert.Equal((480, 240), images.GetImageDimensions(input));
        var crop = new ImageEditRequest { CropRect = new(-20, 40, 120, 300) };
        var output = images.Process(input, crop);
        Assert.Equal((100, 200), images.GetImageDimensions(output.Bytes));
        using var original = SKBitmap.Decode(input);
        using var cropped = SKBitmap.Decode(output.Bytes);
        Assert.Equal(original.GetPixel(0, 40), cropped.GetPixel(0, 0));
        void Check(ImageEditRequest edit, int w, int h)
        {
            var result = images.Process(input, edit);
            Assert.Equal((w, h), (result.Width, result.Height));
            Assert.Equal((w, h), images.GetImageDimensions(result.Bytes));
        }
        Check(crop with { TargetWidth = 30 }, 30, 60);
        Check(crop with { TargetHeight = 60 }, 30, 60);
        Check(crop with { TargetWidth = 80, TargetHeight = 60 }, 30, 60);
        Check(new() { TargetWidth = 80, TargetHeight = 60, MaintainAspectRatio = false }, 80, 60);
        Assert.Throws<ArgumentException>(() => images.Process(input, new() { CropRect = new(500, 0, 2, 2) }));
        Assert.Equal((160, 80), images.GetImageDimensions(images.CreateThumbnail(input)));
        Assert.Equal((480, 240), images.GetImageDimensions(images.CreateThumbnail(input, 500)));
    }

    [Theory]
    [InlineData(ImageExportFormat.Png, SKEncodedImageFormat.Png)]
    [InlineData(ImageExportFormat.Jpeg, SKEncodedImageFormat.Jpeg)]
    [InlineData(ImageExportFormat.Webp, SKEncodedImageFormat.Webp)]
    public void Export(ImageExportFormat format, SKEncodedImageFormat expected)
    {
        var input = Image();
        var result = images.Process(input, new() { Format = format, Quality = 110 });
        using var codec = SKCodec.Create(new MemoryStream(result.Bytes));
        Assert.Equal(expected, codec.EncodedFormat);
        Assert.Equal(format, result.Format);
        if (format != ImageExportFormat.Png)
            Assert.True(images.Process(input, new() { Format = format, Quality = 0 }).Bytes.Length < result.Bytes.Length);
    }

    [Theory]
    [InlineData(AnnotationToolKind.Arrow)]
    [InlineData(AnnotationToolKind.Text)]
    [InlineData(AnnotationToolKind.Highlight)]
    [InlineData(AnnotationToolKind.Mosaic)]
    [InlineData(AnnotationToolKind.Blur)]
    [InlineData(AnnotationToolKind.Pen)]
    public void AnnotationsChangePixelsLocally(AnnotationToolKind kind)
    {
        var input = Image();
        var annotation = new ImageAnnotation
        {
            Kind = kind,
            StartX = 50,
            StartY = 80,
            EndX = 200,
            EndY = 190,
            Text = "Test",
            Points = kind == AnnotationToolKind.Pen
                ? [new(50, 80), new(110, 140), new(160, 120), new(200, 190)]
                : null
        };
        using var before = SKBitmap.Decode(input);
        using var after = SKBitmap.Decode(images.Process(input, new() { Annotations = [annotation] }).Bytes);
        Assert.False(before.Pixels.SequenceEqual(after.Pixels));
        Assert.Equal(before.GetPixel(10, 10), after.GetPixel(10, 10));
        if (kind == AnnotationToolKind.Mosaic) Assert.Equal(before.GetPixel(50, 80), after.GetPixel(55, 85));
    }

    [Fact]
    public void MetadataPrefersOpenGraph()
    {
        const string url = "https://example.org";
        const string html = "<TITLE> A &amp; B </TITLE><meta name='description' content='plain &quot;text&quot;'>";
        var plain = HttpUrlMetadataService.ParseHtml(url, html);
        Assert.Equal("A & B", plain.Title);
        Assert.Equal("plain \"text\"", plain.Description);
        var og = HttpUrlMetadataService.ParseHtml(url, html +
            """<meta content="X &gt; Y" property="og:title"><meta property='og:description' content='A&#39;s'>""");
        Assert.Equal("X > Y", og.Title);
        Assert.Equal("A's", og.Description);
    }

    [Theory]
    [InlineData("file:///test")]
    [InlineData("http://localhost")]
    [InlineData("http://127.1.2.3")]
    [InlineData("https://192.168.1.1")]
    [InlineData("http://172.31.0.1")]
    [InlineData("http://10.0.0.1")]
    [InlineData("http://[::1]")]
    [InlineData("http://[fd00::1]")]
    [InlineData("http://[::ffff:10.0.0.1]")]
    public async Task RejectsPrivateAddresses(string url)
    {
        Assert.Null(await new HttpUrlMetadataService().FetchAsync(url, new CancellationToken(true)));
    }

    [Fact]
    public async Task RecentFiles()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var service = new WatcherRecentFilesService();
            service.ConfigureFolders([folder.FullName]);
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            service.FilesChanged += (_, _) => changed.TrySetResult();
            foreach (string name in new[] { "old.txt", "new.pdf", "a.tmp", "desktop.ini", "~$abc", "a.crdownload" })
                File.WriteAllText(Path.Combine(folder.FullName, name), "data");
            File.SetLastWriteTimeUtc(Path.Combine(folder.FullName, "old.txt"), DateTime.UtcNow.AddDays(-1));
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(new[] { "new.pdf", "old.txt" }, service.GetRecentFiles().Select(f => f.FileName));
            Assert.Equal("old.txt", Assert.Single(service.GetRecentFiles(searchFilter: "OLD")).FileName);
            Assert.Equal("new.pdf", Assert.Single(service.GetRecentFiles(1)).FileName);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task Ocr()
    {
        var service = new WindowsOcrService();
        var invalid = await service.RecognizeAsync([1, 2, 3]);
        Assert.False(invalid.Succeeded);
        Assert.NotEmpty(invalid.ErrorMessage!);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RecognizeAsync([], new CancellationToken(true)));
        if (!service.IsSupported) return;
        var result = await service.RecognizeAsync(Image(true));
        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.NotEmpty(result.LanguageTag!);
        Assert.NotEmpty(result.Text);
        string path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, Image(true));
            Assert.Equal(result.Text, (await service.RecognizeFileAsync(path)).Text);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void OcrNormalizeRemovesJapaneseGapsPreservingEnglishSpaces()
    {
        var raw = "請 求 書 番 号 : INV-2026-1215\r\n合 計 金 額 : ¥ 128,000\nHello World Q4 Metrics";
        var normalized = WindowsOcrService.NormalizeOcrText(raw);
        Assert.Equal("請求書番号: INV-2026-1215\n合計金額:¥128,000\nHello World Q4 Metrics", normalized);
    }

    [Fact]
    public void OcrPreprocessUpscalesPadsAndInvertsDarkBackground()
    {
        using var dark = new SKBitmap(160, 60);
        using (var canvas = new SKCanvas(dark))
        {
            canvas.Clear(new SKColor(18, 22, 30));
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            using var font = new SKFont(SKTypeface.FromFamilyName("Yu Gothic UI"), 20);
            canvas.DrawText("DARK UI", 20, 38, SKTextAlign.Left, font, paint);
        }
        using var encoded = dark.Encode(SKEncodedImageFormat.Png, 100);
        var prepared = WindowsOcrService.PreprocessForOcr(encoded.ToArray());
        using var output = SKBitmap.Decode(prepared);
        Assert.NotNull(output);
        Assert.Equal(160 * 3 + 48, output.Width);
        Assert.Equal(60 * 3 + 48, output.Height);
        // Outer padding is white, and dark background interior is inverted to bright white/light-gray
        Assert.Equal(SKColors.White, output.GetPixel(4, 4));
        var bgPixel = output.GetPixel(30, 30);
        Assert.True(bgPixel.Red > 200 && bgPixel.Green > 200 && bgPixel.Blue > 200,
            $"Expected inverted light background, got {bgPixel}");
    }

    [Fact]
    public void SwitchableOcrReportsStatusAndSwitchesActiveEngine()
    {
        var tempDir = Directory.CreateTempSubdirectory();
        try
        {
            using var svc = new SwitchableOcrService(tempDir.FullName, OcrEngineKind.WindowsOcr);
            var status1 = svc.GetStatus();
            Assert.Equal(OcrEngineKind.WindowsOcr, status1.ActiveEngine);
            Assert.False(status1.OnnxModelsReady);

            svc.ActiveEngine = OcrEngineKind.RapidOcrOnnx;
            var status2 = svc.GetStatus();
            Assert.Equal(OcrEngineKind.RapidOcrOnnx, status2.ActiveEngine);
            Assert.True(svc.IsSupported);
        }
        finally { tempDir.Delete(true); }
    }

    [Fact]
    public async Task RapidOcrOnnxRecognizesJapaneseAndEnglishWhenModelsPresent()
    {
        using var svc = new RapidOcrOnnxService();
        if (!svc.AreModelsReady) return;

        using var bitmap = new SKBitmap(560, 180);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(22, 26, 36)); // Dark UI capture
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            using var font = new SKFont(SKTypeface.FromFamilyName("Yu Gothic UI"), 32);
            canvas.DrawText("請求書番号 INV-2026", 28, 72, SKTextAlign.Left, font, paint);
            canvas.DrawText("合計金額 128,000円", 28, 132, SKTextAlign.Left, font, paint);
        }
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var result = await svc.RecognizeAsync(encoded.ToArray());
        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal("onnx-ppocrv6", result.LanguageTag);
        Assert.Contains("請求書", result.Text);
        Assert.Contains("INV-2026", result.Text);
        Assert.Contains("128,000", result.Text);
    }

    [Fact]
    public void PasteImageNormalizationPassesThroughPngAndConvertsWebp()
    {
        var png = Image();
        var passthrough = Win32PasteService.NormalizeImageBytesForClipboard(png);
        Assert.Same(png, passthrough);

        var webp = images.Process(png, new() { Format = ImageExportFormat.Webp, Quality = 80 }).Bytes;
        var converted = Win32PasteService.NormalizeImageBytesForClipboard(webp);
        Assert.NotSame(webp, converted);
        Assert.True(converted.Length > 8);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, converted[..4]);
    }
}
