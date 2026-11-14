using Microsoft.Win32.SafeHandles;

namespace SystemMonitoring.Services;

/// <summary>
/// 读取 AMD Ryzen（Zen 系列）CPU 温度（Tctl/Tdie）。
/// 通过 SMN 寄存器 0x59800 读取，换算方法与 Linux 内核 k10temp 一致。
/// 驱动不可用时返回 null，由界面显示为 "--"。
/// </summary>
internal sealed class AmdCpuTemperatureSampler : IDisposable
{
    private const uint SmnIndexRegister = 0x60;   // SMN 索引寄存器（PCI 配置空间偏移）
    private const uint SmnDataRegister = 0x64;    // SMN 数据寄存器
    private const uint ZenTctlRegister = 0x59800; // SMU::THM::THM_TCNT_CUR_TMP

    // AMD 根复合体（Root Complex）BDF 0:0:0
    private const uint RootComplexPciAddress = 0;

    private readonly object _gate = new();
    private readonly SafeFileHandle? _handle;
    private DateTime _lastReadUtc;
    private double? _cached;

    public AmdCpuTemperatureSampler()
    {
        try
        {
            _handle = WinRing0Driver.Open();
        }
        catch
        {
            _handle = null;
        }
    }

    public double? SampleCelsius()
    {
        lock (_gate)
        {
            if ((DateTime.UtcNow - _lastReadUtc).TotalSeconds >= 2)
            {
                _cached = ReadTctl();
                _lastReadUtc = DateTime.UtcNow;
            }
            return _cached;
        }
    }

    private double? ReadTctl()
    {
        if (_handle is null || _handle.IsInvalid)
            return null;

        try
        {
            if (!WinRing0Driver.WritePciDword(_handle, RootComplexPciAddress, SmnIndexRegister, ZenTctlRegister))
                return null;

            if (!WinRing0Driver.ReadPciDword(_handle, RootComplexPciAddress, SmnDataRegister, out uint raw))
                return null;

            uint code = (raw >> 21) & 0x7FF;
            double tctl = code * 0.125;

            // k10temp：RANGE_SEL（bit19）或 TJ_SEL（bits17:16 == 11）置位时为极低温场景，减 49°C
            if ((raw & 0x80000) != 0 || (raw & 0x30000) == 0x30000)
                tctl -= 49.0;

            if (tctl <= 0 || tctl >= 125)
                return null;

            return Math.Round(tctl, 1);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        _handle?.Dispose();
    }
}
