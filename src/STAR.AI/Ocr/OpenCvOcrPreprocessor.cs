using System.Text.RegularExpressions;
using OpenCvSharp;

namespace STAR.AI.Ocr;

/// <summary>
/// Fast, cross-platform OpenCV OCR preprocessor replacing nested System.Drawing
/// GetPixel/SetPixel loops (eliminates CA1416 and cuts preprocessing time dramatically).
/// </summary>
public static class OpenCvOcrPreprocessor
{
    public static Mat PreprocessForOcr(Mat input, int maxWidth = 2400, int maxHeight = 1800)
    {
        if (input == null || input.Empty())
            throw new ArgumentException("Input image is empty.", nameof(input));

        using var resized = new Mat();
        if (input.Width < maxWidth && input.Height < maxHeight)
        {
            var newW = Math.Min(input.Width * 2, maxWidth);
            var newH = Math.Min(input.Height * 2, maxHeight);
            Cv2.Resize(input, resized, new Size(newW, newH), interpolation: InterpolationFlags.Cubic);
        }
        else
        {
            input.CopyTo(resized);
        }

        using var gray = new Mat();
        if (resized.Channels() == 3)
            Cv2.CvtColor(resized, gray, ColorConversionCodes.BGR2GRAY);
        else if (resized.Channels() == 4)
            Cv2.CvtColor(resized, gray, ColorConversionCodes.BGRA2GRAY);
        else
            resized.CopyTo(gray);

        using var contrasted = new Mat();
        using var clahe = Cv2.CreateCLAHE(2.0, new Size(8, 8));
        clahe.Apply(gray, contrasted);

        using var denoised = new Mat();
        Cv2.MedianBlur(contrasted, denoised, 3);

        var binary = new Mat();
        Cv2.AdaptiveThreshold(denoised, binary, 255, AdaptiveThresholdTypes.GaussianC, ThresholdTypes.Binary, 19, 5);
        return binary;
    }

    public static byte[] PreprocessToPngBytes(byte[] imageBytes)
    {
        using var src = Cv2.ImDecode(imageBytes, ImreadModes.Color);
        if (src.Empty())
            throw new InvalidOperationException("Unable to decode image bytes.");

        using var processed = PreprocessForOcr(src);
        Cv2.ImEncode(".png", processed, out var pngBytes);
        return pngBytes;
    }
}

public sealed record DocumentClassificationResult(
    string DocumentClass,
    double Confidence,
    IReadOnlyDictionary<string, IReadOnlyList<string>> ExtractedFields);

/// <summary>
/// Deterministic rule-based document classifier & field extractor (no fabricated values).
/// </summary>
public static partial class DocumentFieldExtractor
{
    public static DocumentClassificationResult Analyze(string text)
    {
        var source = text ?? string.Empty;
        var lower = source.ToLowerInvariant();

        var emails = EmailRegex().Matches(source).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();
        var dates = DateRegex().Matches(source).Select(m => m.Value).Distinct().Take(10).ToList();
        var amounts = AmountRegex().Matches(source).Select(m => m.Value).Distinct().Take(10).ToList();
        var refs = RefRegex().Matches(source).Select(m => m.Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();

        var fields = new Dictionary<string, IReadOnlyList<string>>
        {
            ["emails"] = emails,
            ["dates"] = dates,
            ["amounts"] = amounts,
            ["referenceNumbers"] = refs
        };

        string docClass;
        double conf;
        if (lower.Contains("invoice") || lower.Contains("bill to") || (amounts.Count > 0 && refs.Count > 0))
        {
            docClass = "Invoice";
            conf = 0.80;
        }
        else if (lower.Contains("receipt") || lower.Contains("subtotal") || lower.Contains("total"))
        {
            docClass = "Receipt";
            conf = 0.72;
        }
        else if (lower.Contains("report") || lower.Contains("summary") || lower.Contains("analysis"))
        {
            docClass = "Report";
            conf = 0.65;
        }
        else if (source.Length > 0)
        {
            docClass = "General";
            conf = 0.50;
        }
        else
        {
            docClass = "Empty";
            conf = 0.0;
        }

        return new DocumentClassificationResult(docClass, conf, fields);
    }

    [GeneratedRegex(@"[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.\-]+\.[a-zA-Z]{2,}")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?:\d{4}-\d{2}-\d{2}|\d{1,2}[/\-]\d{1,2}[/\-]\d{2,4})\b")]
    private static partial Regex DateRegex();

    [GeneratedRegex(@"(?:USD|EUR|GBP|INR|\$|€|£|₹)\s?\d{1,3}(?:,\d{3})*(?:\.\d{2})?")]
    private static partial Regex AmountRegex();

    [GeneratedRegex(@"\b(?:INV|REF|PO|ORD)[-#:\s]?[A-Z0-9]{3,16}\b", RegexOptions.IgnoreCase)]
    private static partial Regex RefRegex();
}
