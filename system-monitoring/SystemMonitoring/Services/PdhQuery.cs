using System.Runtime.InteropServices;

namespace SystemMonitoring.Services;

/// <summary>
/// PDH 查询封装。数组结果读取复用同一块非托管缓冲区，避免每秒分配。
/// </summary>
internal sealed class PdhQuery : IDisposable
{
    private const uint PdhFormatDouble = 0x00000200;
    private const uint ErrorSuccess = 0;
    private const uint PdhMoreData = 0x800007D2;
    private const int MaxInstanceNameLength = 512;

    private static readonly int ItemSize = Marshal.SizeOf<PdhFmtCounterValueItem>();

    private IntPtr _query;
    private readonly Dictionary<string, IntPtr> _counters = new(StringComparer.Ordinal);
    private IntPtr _arrayBuffer;
    private uint _arrayBufferSize;

    public PdhQuery()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != ErrorSuccess)
            _query = IntPtr.Zero;
    }

    public bool AddEnglishCounter(string key, string path)
    {
        if (_query == IntPtr.Zero) return false;
        uint status = PdhAddEnglishCounterW(_query, path, IntPtr.Zero, out var counter);
        if (status != ErrorSuccess) return false;
        _counters[key] = counter;
        return true;
    }

    public bool Collect()
        => _query != IntPtr.Zero && PdhCollectQueryData(_query) == ErrorSuccess;

    /// <summary>读取全部实例到字典；实例名需要字符串，供低频（5 秒）采样使用。</summary>
    public IReadOnlyDictionary<string, double>? ReadArray(string key)
    {
        if (!TryFillArray(key, out uint itemCount)) return null;

        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < itemCount; index++)
        {
            var item = Marshal.PtrToStructure<PdhFmtCounterValueItem>(_arrayBuffer + (index * ItemSize));
            string? name = Marshal.PtrToStringUni(item.Name);
            if (string.IsNullOrWhiteSpace(name) || item.Value.Status > 1)
                continue;
            result[name] = item.Value.DoubleValue;
        }
        return result;
    }

    /// <summary>
    /// 在全部实例中找出“名称包含任一标记”的最大数值。
    /// 直接比对非托管字符串，不创建任何托管字符串，适合每秒调用的高频路径。
    /// 注意：GPU Engine 实例名里的 LUID 是大写十六进制，必须按忽略大小写比对。
    /// </summary>
    public unsafe double? MaxValueContainingAny(string key, IReadOnlyList<string> markers)
    {
        if (markers.Count == 0) return null;
        if (!TryFillArray(key, out uint itemCount)) return null;

        double? max = null;
        byte* start = (byte*)_arrayBuffer;
        for (int index = 0; index < itemCount; index++)
        {
            var item = (PdhFmtCounterValueItem*)(start + (index * ItemSize));
            if (item->Value.Status > 1) continue;
            double value = item->Value.DoubleValue;
            if (value < 0) continue;
            if (item->Name == IntPtr.Zero) continue;

            char* namePointer = (char*)item->Name;
            int length = 0;
            while (length < MaxInstanceNameLength && namePointer[length] != '\0') length++;
            if (length == 0) continue;

            var name = new ReadOnlySpan<char>(namePointer, length);
            bool matched = false;
            for (int markerIndex = 0; markerIndex < markers.Count; markerIndex++)
            {
                if (name.IndexOf(markers[markerIndex].AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    matched = true;
                    break;
                }
            }
            if (!matched) continue;
            if (max is null || value > max.Value) max = value;
        }
        return max;
    }

    private bool TryFillArray(string key, out uint itemCount)
    {
        itemCount = 0;
        if (!_counters.TryGetValue(key, out var counter)) return false;

        uint bufferSize = 0;
        uint count = 0;
        uint status = PdhGetFormattedCounterArrayW(
            counter,
            PdhFormatDouble,
            ref bufferSize,
            ref count,
            IntPtr.Zero);
        if (status != PdhMoreData || bufferSize == 0) return false;

        if (_arrayBuffer == IntPtr.Zero || _arrayBufferSize < bufferSize)
        {
            if (_arrayBuffer != IntPtr.Zero) Marshal.FreeHGlobal(_arrayBuffer);
            _arrayBuffer = Marshal.AllocHGlobal((int)bufferSize);
            _arrayBufferSize = bufferSize;
        }

        status = PdhGetFormattedCounterArrayW(
            counter,
            PdhFormatDouble,
            ref bufferSize,
            ref count,
            _arrayBuffer);
        if (status != ErrorSuccess) return false;

        itemCount = count;
        return true;
    }

    public void Dispose()
    {
        if (_arrayBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_arrayBuffer);
            _arrayBuffer = IntPtr.Zero;
            _arrayBufferSize = 0;
        }

        if (_query == IntPtr.Zero) return;
        PdhCloseQuery(_query);
        _query = IntPtr.Zero;
        _counters.Clear();
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct PdhFmtCounterValue
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValueItem
    {
        public IntPtr Name;
        public PdhFmtCounterValue Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(
        IntPtr query,
        string fullCounterPath,
        IntPtr userData,
        out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(
        IntPtr counter,
        uint format,
        ref uint bufferSize,
        ref uint itemCount,
        IntPtr itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
