using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SystemMonitoring.Services;

internal sealed record DiskDeviceInfo(int Number, string Name, bool IsRemovable, IReadOnlyList<string> DriveLetters);

internal static class DiskDeviceDiscovery
{
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const uint OpenExisting = 3;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    public static DiskDeviceInfo FromCounterInstance(int number, string counterInstance)
    {
        var letters = DiskInstanceParser.ExtractDriveLetters(counterInstance);
        bool removableByDriveType = letters.Any(IsRemovableDriveLetter);

        string model = "";
        bool removableByDevice = false;
        using var handle = CreateFileW(
            $@"\\.\PhysicalDrive{number}",
            0,
            FileShare.Read | FileShare.Write,
            IntPtr.Zero,
            OpenExisting,
            0,
            IntPtr.Zero);
        if (!handle.IsInvalid)
            TryReadDescriptor(handle, out model, out removableByDevice);

        bool removable = removableByDriveType || removableByDevice;
        string fallback = removable ? "可移动磁盘" : $"磁盘 {number}";
        string name = string.IsNullOrWhiteSpace(model) ? fallback : model;
        if (letters.Count > 0)
            name += $"（{string.Join("、", letters)}）";

        return new DiskDeviceInfo(number, name, removable, letters);
    }

    private static bool IsRemovableDriveLetter(string drive)
    {
        try
        {
            return GetDriveTypeW(drive + "\\") == 2;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryReadDescriptor(SafeFileHandle handle, out string model, out bool removable)
    {
        model = "";
        removable = false;
        var query = new byte[12];
        var output = new byte[1024];
        if (!DeviceIoControl(
                handle,
                IoctlStorageQueryProperty,
                query,
                query.Length,
                output,
                output.Length,
                out int returned,
                IntPtr.Zero) || returned < 36)
        {
            return false;
        }

        removable = output[10] != 0;
        uint vendorOffset = BitConverter.ToUInt32(output, 12);
        uint productOffset = BitConverter.ToUInt32(output, 16);
        int busType = BitConverter.ToInt32(output, 28);
        removable |= busType is 7 or 12 or 13; // USB / SD / MMC

        string vendor = ReadAnsiString(output, vendorOffset);
        string product = ReadAnsiString(output, productOffset);
        model = string.Join(' ', new[] { vendor, product }.Where(value => value.Length > 0)).Trim();
        return true;
    }

    private static string ReadAnsiString(byte[] buffer, uint offset)
    {
        if (offset == 0 || offset >= buffer.Length) return "";
        int start = (int)offset;
        int end = Array.IndexOf(buffer, (byte)0, start);
        if (end < 0) end = buffer.Length;
        return Encoding.ASCII.GetString(buffer, start, end - start).Trim();
    }

    [Flags]
    private enum FileShare : uint
    {
        Read = 1,
        Write = 2
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        FileShare shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint controlCode,
        byte[] input,
        int inputSize,
        byte[] output,
        int outputSize,
        out int bytesReturned,
        IntPtr overlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetDriveTypeW(string rootPathName);
}

internal static class DiskInstanceParser
{
    public static bool TryGetDiskNumber(string instanceName, out int number)
    {
        number = -1;
        int index = 0;
        while (index < instanceName.Length && char.IsWhiteSpace(instanceName[index])) index++;
        int start = index;
        while (index < instanceName.Length && char.IsDigit(instanceName[index])) index++;
        return index > start && int.TryParse(instanceName[start..index], out number);
    }

    public static IReadOnlyList<string> ExtractDriveLetters(string instanceName)
    {
        var result = new List<string>();
        for (int index = 0; index + 1 < instanceName.Length; index++)
        {
            if (char.IsLetter(instanceName[index]) && instanceName[index + 1] == ':')
            {
                string drive = char.ToUpperInvariant(instanceName[index]) + ":";
                if (!result.Contains(drive, StringComparer.OrdinalIgnoreCase))
                    result.Add(drive);
                index++;
            }
        }
        return result;
    }
}
