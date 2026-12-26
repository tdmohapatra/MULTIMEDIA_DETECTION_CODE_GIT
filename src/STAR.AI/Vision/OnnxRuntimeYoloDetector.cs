using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using OpenCvSharp.Dnn;
using STAR.Application.Abstractions;
using STAR.Domain.Geometry;
using STAR.Domain.Vision;

namespace STAR.AI.Vision;

/// <summary>
/// Thread-safe ONNX Runtime YOLOv8 detector with aspect-ratio-preserving letterbox
/// preprocessing, reusable input tensor buffer (no per-frame 4.9 MB LOH allocation),
/// dynamic/static input shape detection, and CPU / DirectML execution provider selection.
/// </summary>
public sealed class OnnxRuntimeYoloDetector : IDisposable
{
    public static readonly string[] CocoClassNames =
    {
        "person","bicycle","car","motorcycle","airplane","bus","train","truck","boat","traffic light",
        "fire hydrant","stop sign","parking meter","bench","bird","cat","dog","horse","sheep","cow",
        "elephant","bear","zebra","giraffe","backpack","umbrella","handbag","tie","suitcase","frisbee",
        "skis","snowboard","sports ball","kite","baseball bat","baseball glove","skateboard","surfboard","tennis racket","bottle",
        "wine glass","cup","fork","knife","spoon","bowl","banana","apple","sandwich","orange",
        "broccoli","carrot","hot dog","pizza","donut","cake","chair","couch","potted plant","bed",
        "dining table","toilet","tv","laptop","mouse","remote","keyboard","cell phone","microwave","oven",
        "toaster","sink","refrigerator","book","clock","vase","scissors","teddy bear","hair drier","toothbrush"
    };

    private static readonly HashSet<string> AnimalClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "cat", "dog", "bird", "horse", "cow", "sheep", "elephant", "bear", "zebra", "giraffe"
    };

    private readonly object _inferLock = new();
    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly int? _fixedInputSize;
    private readonly List<NamedOnnxValue> _reusableInputs = new(1);
    private float[] _inputBuffer = Array.Empty<float>();
    private byte[] _bgrBuffer = Array.Empty<byte>();
    private int _bufferInputSize;
    private bool _disposed;

    public string ActiveProvider { get; }
    public int? FixedInputSize => _fixedInputSize;

    public OnnxRuntimeYoloDetector(string modelPath, string requestedProvider = "ort-cpu")
    {
        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
            throw new FileNotFoundException($"YOLO ONNX model not found: {modelPath}");

        (_session, ActiveProvider) = CreateSessionWithFallback(modelPath, requestedProvider);
        _inputName = _session.InputMetadata.Keys.First();

        var dims = _session.InputMetadata[_inputName].Dimensions;
        if (dims.Length == 4 && dims[2] > 0 && dims[2] == dims[3])
        {
            _fixedInputSize = dims[2];
        }

        var warmupSize = _fixedInputSize ?? 640;
        EnsureBuffers(warmupSize);
        RunWarmup(warmupSize);
    }

    public YoloDetectionOutput Detect(Mat frameBgr, YoloDetectionOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (frameBgr == null || frameBgr.Empty())
            return new YoloDetectionOutput(Array.Empty<DetectedEntity>(), ActiveProvider, _fixedInputSize ?? 640, 0);

        var requested = Math.Clamp(options.RequestedInputSize, 320, 960);
        var effective = _fixedInputSize ?? requested;
        string? warning = null;
        if (effective != requested)
        {
            warning = $"YOLO model requires static {effective}x{effective} input; overriding requested {requested}x{requested}.";
        }

        var threshold = (float)Math.Clamp(options.ConfidenceThreshold, 0.05, 0.95);
        var nms = (float)Math.Clamp(options.NmsThreshold, 0.20, 0.80);

        var sw = Stopwatch.StartNew();
        using var bgr = EnsureThreeChannelBgr(frameBgr);

        List<DetectedEntity> entities;
        lock (_inferLock)
        {
            EnsureBuffers(effective);
            var (scale, padX, padY) = FillLetterboxTensor(bgr, effective);

            var tensor = new DenseTensor<float>(_inputBuffer.AsMemory(0, 3 * effective * effective), new[] { 1, 3, effective, effective });
            _reusableInputs.Clear();
            _reusableInputs.Add(NamedOnnxValue.CreateFromTensor(_inputName, tensor));

            using var results = _session.Run(_reusableInputs);
            var outputTensor = results.First().AsTensor<float>();
            entities = ParseOutput(outputTensor, bgr.Width, bgr.Height, scale, padX, padY, threshold, nms, options);
        }

        sw.Stop();
        return new YoloDetectionOutput(entities, ActiveProvider, effective, sw.Elapsed.TotalMilliseconds, warning);
    }

    private (float Scale, int PadX, int PadY) FillLetterboxTensor(Mat bgr, int targetSize)
    {
        var scale = Math.Min((float)targetSize / bgr.Width, (float)targetSize / bgr.Height);
        var newW = Math.Max(1, (int)Math.Round(bgr.Width * scale));
        var newH = Math.Max(1, (int)Math.Round(bgr.Height * scale));
        var padX = (targetSize - newW) / 2;
        var padY = (targetSize - newH) / 2;

        using var resized = new Mat();
        Cv2.Resize(bgr, resized, new Size(newW, newH), interpolation: InterpolationFlags.Linear);

        using var canvas = new Mat(targetSize, targetSize, MatType.CV_8UC3, new Scalar(114, 114, 114));
        using var roi = new Mat(canvas, new Rect(padX, padY, newW, newH));
        resized.CopyTo(roi);

        var pixelCount = targetSize * targetSize;
        var byteCount = pixelCount * 3;
        Marshal.Copy(canvas.Data, _bgrBuffer, 0, byteCount);

        const float inv255 = 1f / 255f;
        var planeSize = pixelCount;
        var plane2Offset = pixelCount * 2;
        for (var i = 0; i < pixelCount; i++)
        {
            var bgrIdx = i * 3;
            _inputBuffer[i] = _bgrBuffer[bgrIdx + 2] * inv255;              // R
            _inputBuffer[planeSize + i] = _bgrBuffer[bgrIdx + 1] * inv255;  // G
            _inputBuffer[plane2Offset + i] = _bgrBuffer[bgrIdx] * inv255;   // B
        }

        return (scale, padX, padY);
    }

    private static List<DetectedEntity> ParseOutput(
        Tensor<float> output,
        int frameWidth,
        int frameHeight,
        float scale,
        int padX,
        int padY,
        float threshold,
        float nms,
        YoloDetectionOptions options)
    {
        var dims = output.Dimensions;
        if (dims.Length != 3)
            return new List<DetectedEntity>();

        var d1 = dims[1];
        var d2 = dims[2];
        var isChannelsFirst = d1 == 84;
        var proposalCount = isChannelsFirst ? d2 : d1;
        var featureCount = isChannelsFirst ? d1 : d2;
        if (featureCount < 6 || proposalCount <= 0)
            return new List<DetectedEntity>();

        var boxes = new List<Rect>();
        var scores = new List<float>();
        var labels = new List<string>();
        var categories = new List<string>();

        float At(int proposal, int feature) =>
            isChannelsFirst ? output[0, feature, proposal] : output[0, proposal, feature];

        var invScale = scale > 0 ? 1.0f / scale : 1.0f;

        for (var p = 0; p < proposalCount; p++)
        {
            var w = At(p, 2);
            var h = At(p, 3);
            if (w < 2f || h < 2f) continue;

            var bestScore = 0f;
            var classId = -1;
            for (var c = 4; c < featureCount; c++)
            {
                var score = At(p, c);
                if (score > bestScore)
                {
                    bestScore = score;
                    classId = c - 4;
                }
            }

            if (bestScore < threshold || classId < 0 || classId >= CocoClassNames.Length)
                continue;

            var label = CocoClassNames[classId];
            var category = MapCategory(label);
            if ((category == "Human" && !options.IncludeHuman) ||
                (category == "Animal" && !options.IncludeAnimal) ||
                (category == "Object" && !options.IncludeObject))
                continue;

            var cx = At(p, 0);
            var cy = At(p, 1);

            var x1 = Math.Clamp((cx - (w * 0.5f) - padX) * invScale, 0f, frameWidth);
            var y1 = Math.Clamp((cy - (h * 0.5f) - padY) * invScale, 0f, frameHeight);
            var x2 = Math.Clamp((cx + (w * 0.5f) - padX) * invScale, 0f, frameWidth);
            var y2 = Math.Clamp((cy + (h * 0.5f) - padY) * invScale, 0f, frameHeight);

            var bw = (int)Math.Round(x2 - x1);
            var bh = (int)Math.Round(y2 - y1);
            if (bw < 1 || bh < 1) continue;

            boxes.Add(new Rect((int)Math.Round(x1), (int)Math.Round(y1), bw, bh));
            scores.Add(bestScore);
            labels.Add(label);
            categories.Add(category);
        }

        if (boxes.Count == 0)
            return new List<DetectedEntity>();

        CvDnn.NMSBoxes(boxes, scores, threshold, nms, out var picked);
        var entities = new List<DetectedEntity>(picked.Length);
        foreach (var idx in picked)
        {
            if (idx < 0 || idx >= boxes.Count) continue;
            var bb = boxes[idx];
            entities.Add(new DetectedEntity(
                Category: categories[idx],
                Label: labels[idx],
                Confidence: scores[idx],
                Box: new Box2D(bb.X, bb.Y, bb.Width, bb.Height),
                Source: "yolo"));
        }

        return entities;
    }

    private void EnsureBuffers(int size)
    {
        if (_bufferInputSize == size && _inputBuffer.Length >= 3 * size * size)
            return;

        _bufferInputSize = size;
        _inputBuffer = new float[3 * size * size];
        _bgrBuffer = new byte[3 * size * size];
    }

    private void RunWarmup(int size)
    {
        lock (_inferLock)
        {
            var tensor = new DenseTensor<float>(_inputBuffer.AsMemory(0, 3 * size * size), new[] { 1, 3, size, size });
            using var _ = _session.Run(new[] { NamedOnnxValue.CreateFromTensor(_inputName, tensor) });
        }
    }

    private static (InferenceSession Session, string ActiveProvider) CreateSessionWithFallback(string modelPath, string requestedProvider)
    {
        var normalized = (requestedProvider ?? "ort-cpu").Trim().ToLowerInvariant();
        if (normalized.StartsWith("ort-dml", StringComparison.Ordinal))
        {
            var deviceId = 0;
            var parts = normalized.Split('-');
            if (parts.Length >= 3 && int.TryParse(parts[2], out var parsedDevice))
                deviceId = parsedDevice;

            try
            {
                var dmlOpts = new SessionOptions
                {
                    GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                    ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
                    EnableMemoryPattern = false
                };
                dmlOpts.AppendExecutionProvider_DML(deviceId);
                return (new InferenceSession(modelPath, dmlOpts), $"ort-dml-{deviceId}");
            }
            catch
            {
                // Fall back to CPU below.
            }
        }

        var cpuOpts = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount, 1, 6),
            InterOpNumThreads = 1
        };
        return (new InferenceSession(modelPath, cpuOpts), "ort-cpu");
    }

    private static string MapCategory(string label)
    {
        if (string.Equals(label, "person", StringComparison.OrdinalIgnoreCase))
            return "Human";
        return AnimalClasses.Contains(label) ? "Animal" : "Object";
    }

    private static Mat EnsureThreeChannelBgr(Mat source)
    {
        if (source.Channels() == 3)
            return source.Clone();

        var bgr = new Mat();
        if (source.Channels() == 4)
            Cv2.CvtColor(source, bgr, ColorConversionCodes.BGRA2BGR);
        else if (source.Channels() == 1)
            Cv2.CvtColor(source, bgr, ColorConversionCodes.GRAY2BGR);
        else
            source.ConvertTo(bgr, MatType.CV_8UC3);
        return bgr;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.Dispose();
    }
}
