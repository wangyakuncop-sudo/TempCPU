using System.Diagnostics;
using SystemMonitoring.Models;

namespace SystemMonitoring.Services;

/// <summary>
/// PDH 采样器：GPU 占用每秒采集（挂件显示项），
/// 磁盘 / 显存 / CPU 频率等未显示项改为 5 秒采集一次并缓存，避免每秒解析数百个计数器实例。
/// </summary>
internal sealed class PdhMetricsSampler : IDisposable
{
    private const string DiskRead = "disk-read";
    private const string DiskWrite = "disk-write";
    private const string GpuDedicated = "gpu-dedicated";
    private const string GpuShared = "gpu-shared";
    private const string CpuFrequency = "cpu-frequency";
    private const string GpuEngine = "gpu-engine";

    /// <summary>磁盘、显存、频率的采样间隔（秒）。这些数值不在挂件上显示。</summary>
    private const double SlowSampleIntervalSeconds = 5d;

    private readonly PdhQuery _fast = new();
    private readonly Dictionary<int, DiskDeviceInfo> _diskCache = new();
    private PdhQuery _slow;
    private IReadOnlyList<GraphicsAdapterInfo> _adapters = [];
    private string[] _adapterMarkers = [];
    private StorageMetric _fixedStorage = new("fixed", "固定磁盘", false, null, null);
    private IReadOnlyList<StorageMetric> _removableStorage = [];
    private IReadOnlyList<GpuMetric> _gpuMetrics = [];
    private double? _cpuFrequencyMhz;
    private long _lastSlowSampleTicks;
    private bool _slowSamplePending = true;
    private bool _disposed;

    public PdhMetricsSampler()
    {
        _slow = CreateSlowQuery();
        _slow.Collect();
        _fast.AddEnglishCounter(GpuEngine, @"\GPU Engine(*)\Utilization Percentage");
        _fast.Collect();
        RefreshAdapters();
    }

    private static PdhQuery CreateSlowQuery()
    {
        var query = new PdhQuery();
        query.AddEnglishCounter(DiskRead, @"\PhysicalDisk(*)\Disk Read Bytes/sec");
        query.AddEnglishCounter(DiskWrite, @"\PhysicalDisk(*)\Disk Write Bytes/sec");
        query.AddEnglishCounter(GpuDedicated, @"\GPU Adapter Memory(*)\Dedicated Usage");
        query.AddEnglishCounter(GpuShared, @"\GPU Adapter Memory(*)\Shared Usage");
        query.AddEnglishCounter(CpuFrequency, @"\Processor Information(*)\Processor Frequency");
        return query;
    }

    public void Rebuild()
    {
        _slow.Dispose();
        _slow = CreateSlowQuery();
        _slow.Collect();
        _diskCache.Clear();
        RefreshAdapters();
        _slowSamplePending = true;
        _fast.Collect();
    }

    private void RefreshAdapters()
    {
        _adapters = DxgiAdapterEnumerator.Enumerate();
        if (_adapters.Count == 0)
        {
            _adapterMarkers = [];
            return;
        }

        var markers = new string[_adapters.Count];
        for (int index = 0; index < _adapters.Count; index++)
            markers[index] = _adapters[index].Luid.CounterPrefix;
        _adapterMarkers = markers;
    }

    /// <summary>每秒调用：快速采集 GPU 占用，按需刷新低频数据。</summary>
    public bool Collect()
    {
        bool collected = _fast.Collect();

        long now = Stopwatch.GetTimestamp();
        bool due = _slowSamplePending ||
                   _lastSlowSampleTicks == 0 ||
                   (double)(now - _lastSlowSampleTicks) / Stopwatch.Frequency >= SlowSampleIntervalSeconds;
        if (!due) return collected;

        _slowSamplePending = false;
        _lastSlowSampleTicks = now;
        _slow.Collect();
        var storage = ReadStorage();
        _fixedStorage = storage.Fixed;
        _removableStorage = storage.Removable;
        _gpuMetrics = ReadGpus();
        _cpuFrequencyMhz = ReadCpuFrequencyMhz();
        return collected;
    }

    /// <summary>返回最近一次低频采样的磁盘数据（最多 5 秒陈旧）。</summary>
    public (StorageMetric Fixed, IReadOnlyList<StorageMetric> Removable) SampleStorage()
        => (_fixedStorage, _removableStorage);

    /// <summary>返回最近一次低频采样的显存数据（最多 5 秒陈旧）。</summary>
    public IReadOnlyList<GpuMetric> SampleGpus() => _gpuMetrics;

    /// <summary>返回最近一次低频采样的 CPU 频率（最多 5 秒陈旧）。</summary>
    public double? SampleCpuFrequencyMhz() => _cpuFrequencyMhz;

    /// <summary>每秒调用：只在实例名中匹配显卡 LUID，不分配字符串。</summary>
    public double? SampleGpuCorePercent()
    {
        if (_adapterMarkers.Length == 0) return null;
        return _fast.MaxValueContainingAny(GpuEngine, _adapterMarkers);
    }

    private (StorageMetric Fixed, IReadOnlyList<StorageMetric> Removable) ReadStorage()
    {
        var reads = _slow.ReadArray(DiskRead);
        var writes = _slow.ReadArray(DiskWrite);
        if (reads is null && writes is null)
        {
            return (
                new StorageMetric("fixed", "固定磁盘", false, null, null),
                []);
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (reads is not null) names.UnionWith(reads.Keys);
        if (writes is not null) names.UnionWith(writes.Keys);

        double fixedRead = 0;
        double fixedWrite = 0;
        var removable = new List<StorageMetric>();
        foreach (string instance in names)
        {
            if (instance.Equals("_Total", StringComparison.OrdinalIgnoreCase) ||
                !DiskInstanceParser.TryGetDiskNumber(instance, out int number))
            {
                continue;
            }

            if (!_diskCache.TryGetValue(number, out var disk))
            {
                disk = DiskDeviceDiscovery.FromCounterInstance(number, instance);
                _diskCache[number] = disk;
            }

            double read = reads?.GetValueOrDefault(instance) ?? 0;
            double write = writes?.GetValueOrDefault(instance) ?? 0;
            if (disk.IsRemovable)
            {
                removable.Add(new StorageMetric(
                    $"removable-{number}",
                    disk.Name,
                    true,
                    Math.Max(0, read),
                    Math.Max(0, write)));
            }
            else
            {
                fixedRead += Math.Max(0, read);
                fixedWrite += Math.Max(0, write);
            }
        }

        return (
            new StorageMetric("fixed", "固定磁盘", false, fixedRead, fixedWrite),
            removable.OrderBy(metric => metric.Name, StringComparer.CurrentCultureIgnoreCase).ToArray());
    }

    private IReadOnlyList<GpuMetric> ReadGpus()
    {
        var dedicated = _slow.ReadArray(GpuDedicated);
        var shared = _slow.ReadArray(GpuShared);
        if (_adapters.Count == 0) return [];

        var result = new List<GpuMetric>(_adapters.Count);
        bool hasAnyAdapterCounter = false;
        foreach (var adapter in _adapters)
        {
            bool hasDedicatedCounter = dedicated?.Keys.Any(name =>
                name.StartsWith(adapter.Luid.CounterPrefix, StringComparison.OrdinalIgnoreCase)) == true;
            bool hasSharedCounter = shared?.Keys.Any(name =>
                name.StartsWith(adapter.Luid.CounterPrefix, StringComparison.OrdinalIgnoreCase)) == true;
            if (!hasDedicatedCounter && !hasSharedCounter)
                continue;

            hasAnyAdapterCounter = true;
            var source = adapter.UsesSharedMemory ? shared : dedicated;
            double? used = source is null
                ? null
                : source
                    .Where(pair => pair.Key.StartsWith(adapter.Luid.CounterPrefix, StringComparison.OrdinalIgnoreCase))
                    .Sum(pair => Math.Max(0, pair.Value));

            ulong capacity = adapter.Capacity;
            double? percent = used.HasValue && capacity > 0
                ? Math.Clamp(used.Value / capacity * 100d, 0, 100)
                : null;
            result.Add(new GpuMetric(
                adapter.Luid.CounterPrefix,
                adapter.Name,
                adapter.UsesSharedMemory,
                percent,
                used.HasValue ? (ulong)Math.Max(0, used.Value) : 0,
                capacity));
        }

        // 部分远程显示驱动会让 DXGI 为同一物理 GPU 暴露多个路径；性能计数器只为
        // 真正的适配器 LUID 建立实例。若计数器整体不可用，则按名称和容量去重后显示不可用。
        if (!hasAnyAdapterCounter && dedicated is null && shared is null)
        {
            return _adapters
                .GroupBy(adapter => new
                {
                    adapter.Name,
                    adapter.DedicatedVideoMemory,
                    adapter.SharedSystemMemory
                })
                .Select(group => group.First())
                .Select(adapter => new GpuMetric(
                    adapter.Luid.CounterPrefix,
                    adapter.Name,
                    adapter.UsesSharedMemory,
                    null,
                    0,
                    adapter.Capacity))
                .ToArray();
        }

        return result;
    }

    private double? ReadCpuFrequencyMhz()
    {
        var values = _slow.ReadArray(CpuFrequency);
        if (values is null) return null;
        return values.TryGetValue("_Total", out double total) && total >= 0 ? total : null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _fast.Dispose();
        _slow.Dispose();
    }
}
