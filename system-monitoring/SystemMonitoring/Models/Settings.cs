namespace SystemMonitoring.Models;

public sealed class Settings
{
    public string Theme { get; set; } = "Transparent";
    public string AccentColor { get; set; } = "#00D4E0";
    public bool AutoStart { get; set; } = true;
    public bool ClickThrough { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public bool DesktopMode { get; set; }

    public int CpuWarningThreshold { get; set; } = 70;
    public int CpuCriticalThreshold { get; set; } = 90;
    public int MemoryWarningThreshold { get; set; } = 75;
    public int MemoryCriticalThreshold { get; set; } = 90;

    // 旧版窗口位置（DIP）；保留用于显示器信息失效时安全回退。
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public MonitorWindowPosition? MonitorPosition { get; set; }
}

public sealed class MonitorWindowPosition
{
    public string DeviceName { get; set; } = "";
    public double HorizontalRatio { get; set; }
    public double VerticalRatio { get; set; }
}
