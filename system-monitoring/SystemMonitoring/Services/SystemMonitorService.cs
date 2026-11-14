using SystemMonitoring.Models;

namespace SystemMonitoring.Services;

internal sealed class SystemMonitorService : IDisposable
{
    private readonly object _gate = new();
    private readonly NativeSystemMetrics _native = new();
    private readonly NetworkMetricsSampler _network = new();
    private readonly PdhMetricsSampler _pdh = new();
    private readonly AmdCpuTemperatureSampler _temperature = new();
    private bool _hardwareRefreshRequested;
    private bool _disposed;

    public SystemSnapshot Sample()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_hardwareRefreshRequested)
            {
                _pdh.Rebuild();
                _hardwareRefreshRequested = false;
            }

            _pdh.Collect();
            var storage = _pdh.SampleStorage();
            var network = _network.Sample();
            return new SystemSnapshot(
                _native.SampleCpu(),
                NativeSystemMetrics.SampleMemory(),
                _pdh.SampleGpus(),
                storage.Fixed,
                storage.Removable,
                network.Ethernet,
                network.Wifi,
                _pdh.SampleCpuFrequencyMhz(),
                _temperature.SampleCelsius(),
                _pdh.SampleGpuCorePercent(),
                DateTimeOffset.Now);
        }
    }

    public void RequestHardwareRefresh()
    {
        lock (_gate)
        {
            _hardwareRefreshRequested = true;
            _network.Invalidate();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _pdh.Dispose();
            _temperature.Dispose();
        }
    }
}
