using System.Runtime.InteropServices;

namespace STAR_MUTIMEDIA.Services;

/// <summary>
/// Opt-in Windows user32.dll mouse cursor + left-click bridge driven by smoothed
/// index-fingertip landmarks. Disabled by default; toggled via /api/v2/gestures/os-mouse.
/// </summary>
public static class WindowsMouseBridge
{
    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;

    private static double _smoothX = 0.5;
    private static double _smoothY = 0.5;
    private static DateTime _lastClickUtc = DateTime.MinValue;

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

    public static void MoveCursorNormalized(double normX, double normY, bool mirrorX = true)
    {
        if (!OperatingSystem.IsWindows()) return;
        var x = Math.Clamp(mirrorX ? (1.0 - normX) : normX, 0.0, 1.0);
        var y = Math.Clamp(normY, 0.0, 1.0);

        // Exponential smoothing to prevent hand-jitter.
        _smoothX = (_smoothX * 0.65) + (x * 0.35);
        _smoothY = (_smoothY * 0.65) + (y * 0.35);

        var w = Math.Max(1, GetSystemMetrics(SM_CXSCREEN));
        var h = Math.Max(1, GetSystemMetrics(SM_CYSCREEN));
        SetCursorPos((int)Math.Round(_smoothX * (w - 1)), (int)Math.Round(_smoothY * (h - 1)));
    }

    public static void TryLeftClick(TimeSpan? cooldown = null)
    {
        if (!OperatingSystem.IsWindows()) return;
        var now = DateTime.UtcNow;
        if (now - _lastClickUtc < (cooldown ?? TimeSpan.FromMilliseconds(900)))
            return;

        _lastClickUtc = now;
        mouse_event(MOUSEEVENTF_LEFTDOWN | MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
    }
}
