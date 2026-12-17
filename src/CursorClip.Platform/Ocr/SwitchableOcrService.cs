using CursorClip.Core.Contracts;
using CursorClip.Core.Models;

namespace CursorClip.Platform.Ocr;

public sealed class SwitchableOcrService : IOcrService, IDisposable
{
    private readonly WindowsOcrService _windows;
    private readonly RapidOcrOnnxService _onnx;
    private volatile OcrEngineKind _activeEngine;

    public SwitchableOcrService(string? onnxModelsRootDir = null, OcrEngineKind initialEngine = OcrEngineKind.WindowsOcr)
    {
        _windows = new WindowsOcrService();
        _onnx = new RapidOcrOnnxService(onnxModelsRootDir);
        _activeEngine = initialEngine;
    }

    public OcrEngineKind ActiveEngine
    {
        get => _activeEngine;
        set => _activeEngine = value;
    }

    public bool IsSupported => _activeEngine == OcrEngineKind.RapidOcrOnnx || _windows.IsSupported;

    public OcrEngineStatus GetStatus() => new(
        ActiveEngine: _activeEngine,
        WindowsOcrSupported: _windows.IsSupported,
        OnnxModelsReady: _onnx.AreModelsReady,
        OnnxModelsDirectory: _onnx.ModelsDirectory,
        OnnxModelsSizeBytes: _onnx.GetModelsTotalSizeBytes(),
        LastError: _onnx.LastError);

    public async Task<OcrEngineStatus> PrepareOnnxModelsAsync(CancellationToken ct = default)
    {
        await _onnx.EnsureModelsReadyAsync(ct).ConfigureAwait(false);
        return GetStatus();
    }

    public Task<Core.Models.OcrResult> RecognizeAsync(byte[] imageBytes, CancellationToken ct = default)
        => _activeEngine == OcrEngineKind.RapidOcrOnnx
            ? _onnx.RecognizeAsync(imageBytes, ct)
            : _windows.RecognizeAsync(imageBytes, ct);

    public Task<Core.Models.OcrResult> RecognizeFileAsync(string imagePath, CancellationToken ct = default)
        => _activeEngine == OcrEngineKind.RapidOcrOnnx
            ? _onnx.RecognizeFileAsync(imagePath, ct)
            : _windows.RecognizeFileAsync(imagePath, ct);

    public void Dispose() => _onnx.Dispose();
}
