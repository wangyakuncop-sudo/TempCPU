using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SystemMonitoring.Services;

/// <summary>
/// 通过 WinRing0 内核驱动（openlibsys.org，modified BSD 许可）直接读写 PCI 配置空间，
/// 用于访问 AMD Zen 的 SMN（System Management Network）寄存器。
/// 驱动作为系统服务安装一次后开机自启，主程序以普通权限即可打开设备。
/// </summary>
internal static class WinRing0Driver
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint OpenExisting = 3;
    private const uint FileShareReadWrite = 3;

    private const uint IoctlReadPciConfig = 0x9C406144;   // IOCTL_OLS_READ_PCI_CONFIG
    private const uint IoctlWritePciConfig = 0x9C40A148;  // IOCTL_OLS_WRITE_PCI_CONFIG

    private const string DevicePath = @"\\.\WinRing0_1_2_0";

    /// <summary>打开驱动设备；驱动未安装或被拦截时返回 null。</summary>
    public static SafeFileHandle? Open()
    {
        SafeFileHandle handle = CreateFile(
            DevicePath,
            GenericRead | GenericWrite,
            FileShareReadWrite,
            IntPtr.Zero,
            OpenExisting,
            0,
            IntPtr.Zero);

        return handle.IsInvalid ? null : handle;
    }

    /// <summary>向指定 PCI 设备的配置空间偏移写入一个 DWORD（小端）。</summary>
    public static bool WritePciDword(SafeFileHandle handle, uint pciAddress, uint offset, uint value)
    {
        var inBuf = new byte[12];
        BitConverter.GetBytes(pciAddress).CopyTo(inBuf, 0);
        BitConverter.GetBytes(offset).CopyTo(inBuf, 4);
        BitConverter.GetBytes(value).CopyTo(inBuf, 8);
        return DeviceIoControl(handle, IoctlWritePciConfig, inBuf, (uint)inBuf.Length, null, 0, out _, IntPtr.Zero);
    }

    /// <summary>从指定 PCI 设备的配置空间偏移读取一个 DWORD（小端）。</summary>
    public static bool ReadPciDword(SafeFileHandle handle, uint pciAddress, uint offset, out uint value)
    {
        var inBuf = new byte[8];
        BitConverter.GetBytes(pciAddress).CopyTo(inBuf, 0);
        BitConverter.GetBytes(offset).CopyTo(inBuf, 4);
        var outBuf = new byte[4];

        bool ok = DeviceIoControl(handle, IoctlReadPciConfig, inBuf, (uint)inBuf.Length, outBuf, 4, out _, IntPtr.Zero);
        value = BitConverter.ToUInt32(outBuf, 0);
        return ok;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        byte[]? lpInBuffer,
        uint nInBufferSize,
        byte[]? lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);
}
