using System.Diagnostics;
using System.Net.NetworkInformation;
using SystemMonitoring.Models;

namespace SystemMonitoring.Services;

/// <summary>
/// 网速采样。网卡枚举（GetAllNetworkInterfaces）约需 9 毫秒，改为缓存：
/// 设备变化时立即失效，另有 30 秒兜底刷新，每秒只读取已缓存网卡的字节计数。
/// </summary>
internal sealed class NetworkMetricsSampler
{
    /// <summary>网卡列表缓存的最长有效期（秒）。</summary>
    private const double InterfaceRefreshSeconds = 30d;

    private static readonly string[] VirtualMarkers =
    [
        "virtual", "vmware", "hyper-v", "vpn", "tap", "tunnel", "loopback",
        "host-only", "wsl", "npcap", "bluetooth", "pseudo", "vethernet"
    ];

    private readonly Dictionary<string, ByteTotals> _previous = new(StringComparer.OrdinalIgnoreCase);
    private NetworkInterface[] _ethernetInterfaces = [];
    private NetworkInterface? _wifiInterface;
    private bool _refreshPending = true;
    private long _lastInterfaceRefreshTicks;
    private long _lastTimestamp;
    private string? _cachedWifiInterfaceId;
    private string? _cachedWifiName;
    private long _lastSsidRefreshTimestamp;

    /// <summary>设备热插拔时由上层调用，下一次采样重建网卡缓存。</summary>
    public void Invalidate() => _refreshPending = true;

    public (NetworkMetric Ethernet, NetworkMetric Wifi) Sample()
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = _lastTimestamp == 0
            ? 0
            : (double)(now - _lastTimestamp) / Stopwatch.Frequency;
        _lastTimestamp = now;

        EnsureInterfaces(now);

        var current = new Dictionary<string, ByteTotals>(StringComparer.OrdinalIgnoreCase);
        ulong ethernetSent = 0;
        ulong ethernetReceived = 0;
        bool ethernetConnected = false;
        ulong wifiSent = 0;
        ulong wifiReceived = 0;

        foreach (var item in _ethernetInterfaces)
        {
            if (item.OperationalStatus != OperationalStatus.Up)
            {
                _refreshPending = true;
                continue;
            }

            Accumulate(item, elapsed, ref ethernetSent, ref ethernetReceived, current);
            ethernetConnected = true;
        }

        var wifi = _wifiInterface;
        if (wifi is not null && wifi.OperationalStatus != OperationalStatus.Up)
        {
            _refreshPending = true;
            wifi = null;
        }

        if (wifi is not null)
            Accumulate(wifi, elapsed, ref wifiSent, ref wifiReceived, current);

        _previous.Clear();
        foreach (var pair in current) _previous[pair.Key] = pair.Value;

        double denominator = elapsed > 0 ? elapsed : 1;
        string wifiName = "Wi-Fi";
        if (wifi is not null)
        {
            bool interfaceChanged = !string.Equals(
                _cachedWifiInterfaceId,
                wifi.Id,
                StringComparison.OrdinalIgnoreCase);
            bool refreshDue = _lastSsidRefreshTimestamp == 0 ||
                              (double)(now - _lastSsidRefreshTimestamp) / Stopwatch.Frequency >= 10;
            if (interfaceChanged || refreshDue)
            {
                string? ssid = WlanSsidProvider.GetSsid(wifi.Id);
                _cachedWifiInterfaceId = wifi.Id;
                _cachedWifiName = string.IsNullOrWhiteSpace(ssid) ? "Wi-Fi" : $"Wi-Fi · {ssid}";
                _lastSsidRefreshTimestamp = now;
            }
            wifiName = _cachedWifiName ?? "Wi-Fi";
        }
        else
        {
            _cachedWifiInterfaceId = null;
            _cachedWifiName = null;
            _lastSsidRefreshTimestamp = 0;
        }

        return (
            new NetworkMetric(
                "网线",
                ethernetConnected,
                ethernetConnected ? ethernetSent / denominator : 0,
                ethernetConnected ? ethernetReceived / denominator : 0),
            new NetworkMetric(
                wifiName,
                wifi is not null,
                wifi is not null ? wifiSent / denominator : 0,
                wifi is not null ? wifiReceived / denominator : 0));
    }

    private void Accumulate(
        NetworkInterface item,
        double elapsed,
        ref ulong sentTotal,
        ref ulong receivedTotal,
        Dictionary<string, ByteTotals> current)
    {
        try
        {
            var stats = item.GetIPv4Statistics();
            var totals = new ByteTotals((ulong)stats.BytesSent, (ulong)stats.BytesReceived);
            current[item.Id] = totals;
            if (!_previous.TryGetValue(item.Id, out var before) || elapsed <= 0)
                return;

            if (totals.Sent >= before.Sent) sentTotal += totals.Sent - before.Sent;
            if (totals.Received >= before.Received) receivedTotal += totals.Received - before.Received;
        }
        catch
        {
            // 单张网卡统计失败不影响其他网卡；下一轮重建缓存。
            _refreshPending = true;
        }
    }

    private void EnsureInterfaces(long now)
    {
        bool due = _lastInterfaceRefreshTicks == 0 ||
                   (double)(now - _lastInterfaceRefreshTicks) / Stopwatch.Frequency >= InterfaceRefreshSeconds;
        if (!_refreshPending && !due) return;

        _refreshPending = false;
        _lastInterfaceRefreshTicks = now;

        var interfaces = NetworkInterface.GetAllNetworkInterfaces();
        var ethernet = new List<NetworkInterface>();
        NetworkInterface? wifi = null;
        bool wifiHasGateway = false;

        foreach (var item in interfaces)
        {
            if (item.OperationalStatus != OperationalStatus.Up) continue;

            if (item.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
            {
                bool gateway = HasGateway(item);
                if (wifi is null || (gateway && !wifiHasGateway))
                {
                    wifi = item;
                    wifiHasGateway = gateway;
                }
                continue;
            }

            if (IsPhysicalEthernet(item)) ethernet.Add(item);
        }

        _ethernetInterfaces = ethernet.Count == 0 ? [] : ethernet.ToArray();
        _wifiInterface = wifi;
    }

    internal static bool IsPhysicalEthernet(NetworkInterface item)
    {
        bool ethernetType = item.NetworkInterfaceType is
            NetworkInterfaceType.Ethernet or
            NetworkInterfaceType.Ethernet3Megabit or
            NetworkInterfaceType.FastEthernetFx or
            NetworkInterfaceType.FastEthernetT or
            NetworkInterfaceType.GigabitEthernet;
        if (!ethernetType) return false;

        string value = $"{item.Name} {item.Description}".ToLowerInvariant();
        foreach (string marker in VirtualMarkers)
        {
            if (value.Contains(marker, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    private static bool HasGateway(NetworkInterface item)
    {
        try
        {
            return item.GetIPProperties().GatewayAddresses.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    private readonly record struct ByteTotals(ulong Sent, ulong Received);
}
