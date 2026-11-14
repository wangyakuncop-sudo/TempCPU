using SystemMonitoring.Models;

namespace SystemMonitoring.Services;

internal readonly record struct PixelPoint(int X, int Y);

internal readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
}

internal static class MonitorPositionMath
{
    public static MonitorWindowPosition Capture(string deviceName, PixelRect workArea, PixelRect window)
    {
        int travelX = Math.Max(0, workArea.Width - window.Width);
        int travelY = Math.Max(0, workArea.Height - window.Height);
        return new MonitorWindowPosition
        {
            DeviceName = deviceName,
            HorizontalRatio = travelX == 0 ? 0 : ClampRatio((double)(window.Left - workArea.Left) / travelX),
            VerticalRatio = travelY == 0 ? 0 : ClampRatio((double)(window.Top - workArea.Top) / travelY)
        };
    }

    public static PixelPoint Restore(
        MonitorWindowPosition position,
        PixelRect workArea,
        int windowWidth,
        int windowHeight)
    {
        int travelX = Math.Max(0, workArea.Width - Math.Max(0, windowWidth));
        int travelY = Math.Max(0, workArea.Height - Math.Max(0, windowHeight));
        return new PixelPoint(
            workArea.Left + (int)Math.Round(travelX * ClampRatio(position.HorizontalRatio)),
            workArea.Top + (int)Math.Round(travelY * ClampRatio(position.VerticalRatio)));
    }

    public static PixelPoint Clamp(PixelRect window, PixelRect workArea)
    {
        int maxX = Math.Max(workArea.Left, workArea.Right - window.Width);
        int maxY = Math.Max(workArea.Top, workArea.Bottom - window.Height);
        return new PixelPoint(
            Math.Clamp(window.Left, workArea.Left, maxX),
            Math.Clamp(window.Top, workArea.Top, maxY));
    }

    private static double ClampRatio(double value)
        => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
}
