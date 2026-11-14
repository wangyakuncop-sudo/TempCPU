using System.Runtime.InteropServices;
using System.Text;

namespace SystemMonitoring.Services;

internal static class WlanSsidProvider
{
    private const uint ClientVersion = 2;
    private const int CurrentConnectionOpcode = 7;

    public static string? GetSsid(string interfaceId)
    {
        if (!Guid.TryParse(interfaceId, out var interfaceGuid)) return null;
        if (WlanOpenHandle(ClientVersion, IntPtr.Zero, out _, out var handle) != 0)
            return null;

        try
        {
            int opcode = CurrentConnectionOpcode;
            uint status = WlanQueryInterface(
                handle,
                ref interfaceGuid,
                opcode,
                IntPtr.Zero,
                out _,
                out var data,
                out _);
            if (status != 0 || data == IntPtr.Zero) return null;

            try
            {
                var attributes = Marshal.PtrToStructure<WlanConnectionAttributes>(data);
                int length = (int)Math.Min(attributes.Association.Ssid.Length, 32u);
                return length == 0
                    ? null
                    : Encoding.UTF8.GetString(attributes.Association.Ssid.Bytes, 0, length);
            }
            finally
            {
                WlanFreeMemory(data);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            WlanCloseHandle(handle, IntPtr.Zero);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanConnectionAttributes
    {
        public int InterfaceState;
        public int ConnectionMode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string ProfileName;
        public WlanAssociationAttributes Association;
        public WlanSecurityAttributes Security;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Dot11Ssid
    {
        public uint Length;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] Bytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanAssociationAttributes
    {
        public Dot11Ssid Ssid;
        public int BssType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] Bssid;
        public int PhyType;
        public uint PhyIndex;
        public uint SignalQuality;
        public uint RxRate;
        public uint TxRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanSecurityAttributes
    {
        [MarshalAs(UnmanagedType.Bool)] public bool SecurityEnabled;
        [MarshalAs(UnmanagedType.Bool)] public bool OneXEnabled;
        public int AuthAlgorithm;
        public int CipherAlgorithm;
    }

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(
        uint clientVersion,
        IntPtr reserved,
        out uint negotiatedVersion,
        out IntPtr clientHandle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(
        IntPtr clientHandle,
        ref Guid interfaceGuid,
        int opcode,
        IntPtr reserved,
        out uint dataSize,
        out IntPtr data,
        out int valueType);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);
}
