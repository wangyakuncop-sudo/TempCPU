namespace SystemMonitoring.Models;

public sealed record CpuMetric(string Name, double? Percent);

public sealed record MemoryMetric(double? Percent, ulong UsedBytes, ulong TotalBytes);

public sealed record GpuMetric(
    string Id,
    string Name,
    bool UsesSharedMemory,
    double? Percent,
    ulong UsedBytes,
    ulong TotalBytes);

public sealed record StorageMetric(
    string Id,
    string Name,
    bool IsRemovable,
    double? ReadBytesPerSecond,
    double? WriteBytesPerSecond);

public sealed record NetworkMetric(
    string Name,
    bool Connected,
    double? UploadBytesPerSecond,
    double? DownloadBytesPerSecond);

public sealed record SystemSnapshot(
    CpuMetric Cpu,
    MemoryMetric Memory,
    IReadOnlyList<GpuMetric> Gpus,
    StorageMetric FixedStorage,
    IReadOnlyList<StorageMetric> RemovableStorage,
    NetworkMetric Ethernet,
    NetworkMetric Wifi,
    double? CpuFrequencyMhz,
    double? TemperatureCelsius,
    double? GpuCorePercent,
    DateTimeOffset CapturedAt);
