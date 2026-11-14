using System.Windows.Media;

namespace SystemMonitoring.Services;

internal enum UtilizationState
{
    Normal,
    Warning,
    Critical
}

internal static class ThresholdPolicy
{
    public static readonly SolidColorBrush NormalBrush = Frozen(0x22, 0xC5, 0x5E);
    public static readonly SolidColorBrush WarningBrush = Frozen(0xF5, 0x9E, 0x0B);
    public static readonly SolidColorBrush CriticalBrush = Frozen(0xEF, 0x44, 0x44);

    public static UtilizationState Classify(double percent, int warning, int critical)
        => percent >= critical
            ? UtilizationState.Critical
            : percent >= warning
                ? UtilizationState.Warning
                : UtilizationState.Normal;

    public static SolidColorBrush BrushFor(double percent, int warning, int critical)
        => Classify(percent, warning, critical) switch
        {
            UtilizationState.Critical => CriticalBrush,
            UtilizationState.Warning => WarningBrush,
            _ => NormalBrush
        };

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
