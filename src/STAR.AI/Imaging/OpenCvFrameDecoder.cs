using OpenCvSharp;

namespace STAR.AI.Imaging;

/// <summary>
/// Cross-platform OpenCV image codec helper replacing System.Drawing GDI+ round-trips.
/// Eliminates Windows-only CA1416 dependencies on hot frame decode/encode paths.
/// </summary>
public static class OpenCvFrameDecoder
{
    public static Mat DecodeImageBytes(byte[] imageBytes)
    {
        if (imageBytes == null || imageBytes.Length == 0)
            throw new ArgumentException("Image bytes are empty.", nameof(imageBytes));

        var mat = Cv2.ImDecode(imageBytes, ImreadModes.Color);
        if (mat.Empty())
        {
            mat.Dispose();
            throw new InvalidOperationException("Decoded OpenCV mat is empty.");
        }

        return mat;
    }

    public static Mat DecodeBase64DataUrl(string dataUrlOrBase64)
    {
        if (string.IsNullOrWhiteSpace(dataUrlOrBase64))
            throw new ArgumentException("Image data is empty or null.", nameof(dataUrlOrBase64));

        var commaIndex = dataUrlOrBase64.IndexOf(',');
        var base64Part = commaIndex >= 0 ? dataUrlOrBase64[(commaIndex + 1)..] : dataUrlOrBase64;
        if (string.IsNullOrWhiteSpace(base64Part))
            throw new ArgumentException("Invalid base64 image data.", nameof(dataUrlOrBase64));

        var bytes = Convert.FromBase64String(base64Part);
        return DecodeImageBytes(bytes);
    }

    public static string EncodeJpegDataUrl(Mat frame, int quality = 80)
    {
        if (frame == null || frame.Empty())
            return string.Empty;

        var clamped = Math.Clamp(quality, 10, 100);
        var encodeParams = new[] { new ImageEncodingParam(ImwriteFlags.JpegQuality, clamped) };
        Cv2.ImEncode(".jpg", frame, out var bytes, encodeParams);
        if (bytes == null || bytes.Length == 0)
            throw new InvalidOperationException("Failed to encode frame as JPEG.");

        return "data:image/jpeg;base64," + Convert.ToBase64String(bytes);
    }
}
