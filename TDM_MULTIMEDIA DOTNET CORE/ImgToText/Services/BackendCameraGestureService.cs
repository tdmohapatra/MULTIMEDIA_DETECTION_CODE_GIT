using OpenCvSharp;
using STAR_MUTIMEDIA.Models;

namespace STAR_MUTIMEDIA.Services;

/// <summary>
/// On-demand Windows webcam capture service using OpenCvSharp VideoCapture(0).
/// Serves live JPEG previews for the browser extension popup and feeds frames
/// into IRealTimeDetectionService for continuous gesture tracking.
/// </summary>
public sealed class BackendCameraGestureService : IDisposable
{
    private readonly IRealTimeDetectionService _detectionService;
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private volatile byte[]? _latestJpeg;
    private volatile bool _isRunning;
    private string? _lastError;

    public BackendCameraGestureService(IRealTimeDetectionService detectionService)
    {
        _detectionService = detectionService;
    }

    public bool IsRunning => _isRunning;
    public string? LastError => _lastError;
    public string ProcessingMode { get; set; } = "gesture";
    public int DetectIntervalMs { get; set; } = 180;
    public int JpegQuality { get; set; } = 60;
    public int PreviewDelayMs { get; set; } = 35;
    public int CooldownMs { get; set; } = 800;
    public byte[]? GetLatestJpeg() => _latestJpeg;

    public bool Start(int deviceIndex = 0, string? mode = null)
    {
        lock (_lock)
        {
            if (!string.IsNullOrWhiteSpace(mode))
                ProcessingMode = mode.Trim();
            if (_isRunning) return true;
            _lastError = null;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _isRunning = true;
            _loopTask = Task.Run(() => CaptureLoopAsync(deviceIndex, ct), ct);
            return true;
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _isRunning = false;
            try { _cts?.Cancel(); } catch { }
            try { _loopTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
            _cts?.Dispose();
            _cts = null;
            _loopTask = null;
            _latestJpeg = null;
        }
    }

    private async Task CaptureLoopAsync(int deviceIndex, CancellationToken ct)
    {
        try
        {
            using var cap = new VideoCapture(deviceIndex, VideoCaptureAPIs.DSHOW);
            if (!cap.IsOpened())
                cap.Open(deviceIndex);

            if (!cap.IsOpened())
            {
                _lastError = $"Could not open webcam device {deviceIndex}.";
                _isRunning = false;
                return;
            }

            cap.Set(VideoCaptureProperties.FrameWidth, 640);
            cap.Set(VideoCaptureProperties.FrameHeight, 360);
            cap.Set(VideoCaptureProperties.BufferSize, 1);

            using var frame = new Mat();
            using var small = new Mat();
            var sessionId = $"bgcam-{Guid.NewGuid():N}"[..14];
            var frameNum = 0;
            var lastDetectUtc = DateTime.MinValue;
            Task? inferTask = null;

            while (!ct.IsCancellationRequested && _isRunning)
            {
                if (!cap.Read(frame) || frame.Empty())
                {
                    await Task.Delay(25, ct).ConfigureAwait(false);
                    continue;
                }

                Cv2.Resize(frame, small, new Size(240, 135));
                Cv2.ImEncode(".jpg", small, out var jpg, new ImageEncodingParam(ImwriteFlags.JpegQuality, Math.Clamp(JpegQuality, 20, 95)));
                _latestJpeg = jpg;

                var now = DateTime.UtcNow;
                if ((inferTask == null || inferTask.IsCompleted) && now - lastDetectUtc >= TimeSpan.FromMilliseconds(Math.Clamp(DetectIntervalMs, 50, 1000)))
                {
                    lastDetectUtc = now;
                    frameNum++;
                    var b64 = "data:image/jpeg;base64," + Convert.ToBase64String(jpg);
                    var fn = frameNum;
                    inferTask = Task.Run(async () =>
                    {
                        try
                        {
                            await _detectionService.ProcessFrameAsync(new FrameData
                            {
                                SessionId = sessionId,
                                FrameNumber = fn,
                                ProcessingMode = ProcessingMode,
                                ImageData = b64,
                                ReturnAnnotatedImage = false
                            }).ConfigureAwait(false);
                        }
                        catch { }
                    }, ct);
                }

                await Task.Delay(Math.Clamp(PreviewDelayMs, 15, 200), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _lastError = ex.Message;
        }
        finally
        {
            _isRunning = false;
        }
    }

    public void Dispose() => Stop();
}
