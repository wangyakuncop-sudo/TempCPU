using System.Globalization;

namespace SystemMonitoring.Services;

internal static class RateFormatter
{
    private static readonly string[] Units = ["B/s", "KB/s", "MB/s", "GB/s", "TB/s"];

    public static string Format(double? bytesPerSecond)
    {
        (string number, string unit) = Split(bytesPerSecond);
        return number == "不可用" ? number : $"{number} {unit}";
    }

    public static (string Number, string Unit) Split(double? bytesPerSecond)
    {
        if (!bytesPerSecond.HasValue || !double.IsFinite(bytesPerSecond.Value) || bytesPerSecond.Value < 0)
            return ("不可用", "");

        double value = bytesPerSecond.Value;
        if (value < 0.5) return ("0", "B/s");
        int unitIndex = 0;
        while (value >= 1024 && unitIndex < Units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        string format = unitIndex == 0
            ? "0"
            : value switch
        {
            >= 100 => "0",
            >= 10 => "0.0",
            _ => "0.00"
        };
        return (value.ToString(format, CultureInfo.InvariantCulture), Units[unitIndex]);
    }

    public static string FormatCapacity(ulong bytes)
    {
        if (bytes == 0) return "0 GB";
        double gib = bytes / 1024d / 1024d / 1024d;
        return gib >= 100 ? $"{gib:0} GB" : $"{gib:0.0} GB";
    }
}
