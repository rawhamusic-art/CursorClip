using System.Security.Cryptography;
using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using Microsoft.ML.OnnxRuntime;
using RapidOcrNet;
using SkiaSharp;

namespace CursorClip.Platform.Ocr;

public sealed class RapidOcrOnnxService : IOcrService, IDisposable
{
    private sealed record ModelSpec(string FileName, string Url, string? ExpectedSha256);

    private static readonly ModelSpec DetModel = new(
        "PP-OCRv6_det_small.onnx",
        "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/det/PP-OCRv6_det_small.onnx",
        "090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f");

    private static readonly ModelSpec RecModel = new(
        "PP-OCRv6_rec_small.onnx",
        "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/rec/PP-OCRv6_rec_small.onnx",
        "6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884");

    private static readonly ModelSpec DictModel = new(
        "ppocrv6_small_dict.txt",
        "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/paddle/PP-OCRv6/rec/PP-OCRv6_rec_small/ppocrv6_dict.txt",
        "b5f2bfe2bdd9448429e3e82b51c789775d9b42f2403d082b00662eb77e401c5d");

    private static readonly ModelSpec ClsFallbackModel = new(
        "ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx",
        "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv5/cls/ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx",
        "54379ae5174d026780215fc748a7f31910dee36818e63d49e17dc598ecc82df7");

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    private readonly string _modelsRootDir;
    private readonly string _v6Dir;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private RapidOcr? _engine;
    private bool _disposed;

    public string ModelsDirectory => _v6Dir;
    public string? LastError { get; private set; }
    public bool IsSupported => true;

    public RapidOcrOnnxService(string? modelsRootDir = null)
    {
        _modelsRootDir = Path.GetFullPath(modelsRootDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CursorClip",
            "ocr-models"));
        _v6Dir = Path.Combine(_modelsRootDir, "v6");
    }

    private string DetPath => Path.Combine(_v6Dir, DetModel.FileName);
    private string RecPath => Path.Combine(_v6Dir, RecModel.FileName);
    private string DictPath => Path.Combine(_v6Dir, DictModel.FileName);

    private string ResolveClsPath()
    {
        var verifiedLocal = Path.Combine(_v6Dir, ClsFallbackModel.FileName);
        if (File.Exists(verifiedLocal)) return verifiedLocal;
        var bundled = Path.Combine(AppContext.BaseDirectory, "models", "v5", ClsFallbackModel.FileName);
        return File.Exists(bundled) ? bundled : verifiedLocal;
    }

    public bool AreModelsReady
    {
        get
        {
            var cls = ResolveClsPath();
            return IsNonEmptyFile(DetPath)
                && IsNonEmptyFile(RecPath)
                && IsNonEmptyFile(DictPath)
                && IsNonEmptyFile(cls);
        }
    }

    public long GetModelsTotalSizeBytes()
    {
        long total = 0;
        foreach (var path in new[] { DetPath, RecPath, DictPath })
        {
            if (File.Exists(path))
                total += new FileInfo(path).Length;
        }
        return total;
    }

    public async Task<bool> EnsureModelsReadyAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureModelsLockedAsync(ct).ConfigureAwait(false);
            EnsureEngineLocked();
            LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastError = ex.Message;
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Core.Models.OcrResult> RecognizeFileAsync(string imagePath, CancellationToken ct = default)
    {
        try
        {
            var bytes = await File.ReadAllBytesAsync(imagePath, ct).ConfigureAwait(false);
            return await RecognizeAsync(bytes, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new("", "onnx-ppocrv6", false, ex.Message);
        }
    }

    public async Task<Core.Models.OcrResult> RecognizeAsync(byte[] imageBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (imageBytes == null || imageBytes.Length == 0)
            return new("", "onnx-ppocrv6", false, "Empty image data.");

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureModelsLockedAsync(ct).ConfigureAwait(false);
            EnsureEngineLocked();

            using var bitmap = SKBitmap.Decode(imageBytes);
            if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
                return new("", "onnx-ppocrv6", false, "Failed to decode image.");

            var result = await Task.Run(() => _engine!.Detect(bitmap, RapidOcrOptions.PPOCRv6), ct).ConfigureAwait(false);
            LastError = null;

            var lines = result.TextBlocks?
                .Select(b => (b.Text ?? string.Empty).Trim())
                .Where(t => !string.IsNullOrEmpty(t))
                .ToArray() ?? Array.Empty<string>();

            var text = lines.Length > 0
                ? string.Join("\n", lines)
                : (result.StrRes ?? string.Empty).Replace("\r\n", "\n").Trim();

            return new(text, "onnx-ppocrv6", true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastError = ex.Message;
            return new("", "onnx-ppocrv6", false, $"ONNX OCR failed: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task EnsureModelsLockedAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_v6Dir);

        await DownloadIfMissingAsync(DetModel, DetPath, ct).ConfigureAwait(false);
        await DownloadIfMissingAsync(RecModel, RecPath, ct).ConfigureAwait(false);
        await DownloadIfMissingAsync(DictModel, DictPath, ct).ConfigureAwait(false);

        var clsPath = ResolveClsPath();
        if (!IsNonEmptyFile(clsPath) || !await VerifySha256Async(clsPath, ClsFallbackModel.ExpectedSha256, ct).ConfigureAwait(false))
        {
            await DownloadIfMissingAsync(ClsFallbackModel, Path.Combine(_v6Dir, ClsFallbackModel.FileName), ct).ConfigureAwait(false);
        }
    }

    private void EnsureEngineLocked()
    {
        if (_engine != null) return;

        var clsPath = ResolveClsPath();
        var modelSet = RapidOcrModelSet.PPOCRv6Small with
        {
            DetModelPath = DetPath,
            ClsModelPath = clsPath,
            RecModelPath = RecPath,
            KeysPath = DictPath
        };

        using var sessionOptions = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 6),
            InterOpNumThreads = 1
        };

        var engine = new RapidOcr();
        engine.InitModels(modelSet, sessionOptions);
        _engine = engine;
    }

    private static async Task DownloadIfMissingAsync(ModelSpec spec, string targetPath, CancellationToken ct)
    {
        if (IsNonEmptyFile(targetPath) && await VerifySha256Async(targetPath, spec.ExpectedSha256, ct).ConfigureAwait(false))
            return;

        var tempPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var response = await Http.GetAsync(spec.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dest = File.Create(tempPath))
            {
                await source.CopyToAsync(dest, ct).ConfigureAwait(false);
            }

            if (!await VerifySha256Async(tempPath, spec.ExpectedSha256, ct).ConfigureAwait(false))
                throw new InvalidDataException($"SHA-256 mismatch for {spec.FileName}.");

            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* ignore */ }
            }
        }
    }

    internal static async Task<bool> VerifySha256Async(string path, string? expectedSha256, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(expectedSha256)) return true;
        await using var checkStream = File.OpenRead(path);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(checkStream, ct).ConfigureAwait(false));
        return hash.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsNonEmptyFile(string path)
        => File.Exists(path) && new FileInfo(path).Length > 0;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _engine?.Dispose();
        _engine = null;
        _gate.Dispose();
    }
}
