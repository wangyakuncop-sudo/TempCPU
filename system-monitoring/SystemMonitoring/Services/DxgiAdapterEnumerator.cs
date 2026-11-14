using System.Runtime.InteropServices;

namespace SystemMonitoring.Services;

internal readonly record struct AdapterLuid(uint LowPart, int HighPart)
{
    public string CounterPrefix => $"luid_0x{unchecked((uint)HighPart):x8}_0x{LowPart:x8}";
}

internal sealed record GraphicsAdapterInfo(
    AdapterLuid Luid,
    string Name,
    ulong DedicatedVideoMemory,
    ulong SharedSystemMemory)
{
    public bool UsesSharedMemory => DedicatedVideoMemory < 256UL * 1024 * 1024 && SharedSystemMemory > 0;
    public ulong Capacity => UsesSharedMemory ? SharedSystemMemory : DedicatedVideoMemory;
}

internal static class DxgiAdapterEnumerator
{
    private const int DxgiErrorNotFound = unchecked((int)0x887A0002);
    private const uint DxgiAdapterFlagSoftware = 2;
    private static readonly Guid Factory1Id = new("770AAE78-F26F-4DBA-A829-253C83D1B387");

    public static IReadOnlyList<GraphicsAdapterInfo> Enumerate()
    {
        var result = new List<GraphicsAdapterInfo>();
        IDXGIFactory1? factory = null;
        try
        {
            Guid id = Factory1Id;
            if (CreateDXGIFactory1(ref id, out factory) < 0 || factory is null)
                return result;

            for (uint index = 0; ; index++)
            {
                int status = factory.EnumAdapters1(index, out var adapter);
                if (status == DxgiErrorNotFound) break;
                if (status < 0 || adapter is null) continue;

                try
                {
                    if (adapter.GetDesc1(out var description) < 0 ||
                        (description.Flags & DxgiAdapterFlagSoftware) != 0 ||
                        IsVirtual(description.Description))
                    {
                        continue;
                    }

                    result.Add(new GraphicsAdapterInfo(
                        description.AdapterLuid,
                        description.Description.Trim(),
                        (ulong)description.DedicatedVideoMemory,
                        (ulong)description.SharedSystemMemory));
                }
                finally
                {
                    Marshal.FinalReleaseComObject(adapter);
                }
            }
        }
        catch
        {
            // DXGI 不可用时由上层显示“不可用”。
        }
        finally
        {
            if (factory is not null)
                Marshal.FinalReleaseComObject(factory);
        }

        return result
            .OrderBy(adapter => adapter.UsesSharedMemory)
            .ThenBy(adapter => adapter.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private static bool IsVirtual(string name)
    {
        string value = name.ToLowerInvariant();
        return value.Contains("virtual") ||
               value.Contains("remote") ||
               value.Contains("idd") ||
               value.Contains("basic render");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DxgiAdapterDescription1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSystemId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public AdapterLuid AdapterLuid;
        public uint Flags;
    }

    [ComImport]
    [Guid("29038F61-3839-4626-91FD-086879011A05")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);
        [PreserveSig] int GetParent(ref Guid id, out IntPtr parent);
        [PreserveSig] int EnumOutputs(uint output, out IntPtr outputPointer);
        [PreserveSig] int GetDesc(IntPtr description);
        [PreserveSig] int CheckInterfaceSupport(ref Guid interfaceName, out long userModeDriverVersion);
        [PreserveSig] int GetDesc1(out DxgiAdapterDescription1 description);
    }

    [ComImport]
    [Guid("770AAE78-F26F-4DBA-A829-253C83D1B387")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);
        [PreserveSig] int GetParent(ref Guid id, out IntPtr parent);
        [PreserveSig] int EnumAdapters(uint adapter, out IntPtr adapterPointer);
        [PreserveSig] int MakeWindowAssociation(IntPtr window, uint flags);
        [PreserveSig] int GetWindowAssociation(out IntPtr window);
        [PreserveSig] int CreateSwapChain(IntPtr device, IntPtr description, out IntPtr swapChain);
        [PreserveSig] int CreateSoftwareAdapter(IntPtr module, out IntPtr adapter);
        [PreserveSig] int EnumAdapters1(uint adapter, out IDXGIAdapter1 adapterPointer);
        [return: MarshalAs(UnmanagedType.Bool)] bool IsCurrent();
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid id, out IDXGIFactory1 factory);
}
