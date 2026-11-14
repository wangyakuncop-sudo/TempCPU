using System.Runtime.InteropServices;
using Microsoft.Win32;
using SystemMonitoring.Models;

namespace SystemMonitoring.Services;

internal sealed class NativeSystemMetrics
{
    private ulong _lastIdle;
    private ulong _lastKernel;
    private ulong _lastUser;
    private bool _hasCpuBaseline;

    public string ProcessorName { get; } = ReadProcessorName();

    public CpuMetric SampleCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
            return new CpuMetric(ProcessorName, null);

        ulong idleValue = idle.ToUInt64();
        ulong kernelValue = kernel.ToUInt64();
        ulong userValue = user.ToUInt64();
        if (!_hasCpuBaseline)
        {
            _lastIdle = idleValue;
            _lastKernel = kernelValue;
            _lastUser = userValue;
            _hasCpuBaseline = true;
            return new CpuMetric(ProcessorName, 0);
        }

        ulong idleDelta = idleValue - _lastIdle;
        ulong kernelDelta = kernelValue - _lastKernel;
        ulong userDelta = userValue - _lastUser;
        _lastIdle = idleValue;
        _lastKernel = kernelValue;
        _lastUser = userValue;

        ulong total = kernelDelta + userDelta;
        double percent = total == 0 ? 0 : (1d - ((double)idleDelta / total)) * 100d;
        return new CpuMetric(ProcessorName, Math.Clamp(percent, 0, 100));
    }

    public static MemoryMetric SampleMemory()
    {
        var status = new MemoryStatusEx
        {
            Length = (uint)Marshal.SizeOf<MemoryStatusEx>()
        };
        if (!GlobalMemoryStatusEx(ref status) || status.TotalPhysical == 0)
            return new MemoryMetric(null, 0, 0);

        ulong used = status.TotalPhysical - status.AvailablePhysical;
        return new MemoryMetric(
            Math.Clamp((double)used / status.TotalPhysical * 100d, 0, 100),
            used,
            status.TotalPhysical);
    }

    private static string ReadProcessorName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key?.GetValue("ProcessorNameString") is string value)
                return NormalizeProcessorName(value);
        }
        catch
        {
            // 后备名称足以继续监控。
        }

        return "处理器";
    }

    internal static string NormalizeProcessorName(string value)
        => string.Join(' ', value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Replace("(R)", "®", StringComparison.Ordinal)
            .Replace("(TM)", "™", StringComparison.Ordinal);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
        public readonly ulong ToUInt64() => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
