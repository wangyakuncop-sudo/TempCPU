using SystemMonitoring;
using SystemMonitoring.Models;
using SystemMonitoring.Services;

AssertEqual("0 B/s", RateFormatter.Format(0), "zero rate");
AssertEqual("850 B/s", RateFormatter.Format(850), "bytes rate");
AssertEqual("1.00 KB/s", RateFormatter.Format(1024), "kilobyte boundary");
AssertEqual("1.00 MB/s", RateFormatter.Format(1024 * 1024), "megabyte boundary");
AssertEqual("1.00 GB/s", RateFormatter.Format(1024d * 1024 * 1024), "gigabyte boundary");
AssertEqual("不可用", RateFormatter.Format(null), "unavailable rate");

AssertEqual(UtilizationState.Normal, ThresholdPolicy.Classify(69.99, 70, 90), "cpu normal");
AssertEqual(UtilizationState.Warning, ThresholdPolicy.Classify(70, 70, 90), "cpu warning");
AssertEqual(UtilizationState.Critical, ThresholdPolicy.Classify(90, 70, 90), "cpu critical");

AssertTrue(DiskInstanceParser.TryGetDiskNumber("0 C: D:", out int disk) && disk == 0, "disk instance number");
AssertSequence(["C:", "D:"], DiskInstanceParser.ExtractDriveLetters("0 C: D:"), "disk drive letters");
AssertTrue(!DiskInstanceParser.TryGetDiskNumber("_Total", out _), "total is not a disk");

var remembered = MonitorPositionMath.Capture(
    @"\\.\DISPLAY2",
    new PixelRect(-1920, 0, 0, 1080),
    new PixelRect(-420, 120, -40, 820));
var restored = MonitorPositionMath.Restore(remembered, new PixelRect(0, 0, 2560, 1440), 380, 700);
AssertTrue(restored.X >= 0 && restored.X <= 2180, "restored x is visible");
AssertTrue(restored.Y >= 0 && restored.Y <= 740, "restored y is visible");

AssertTrue(SettingsWindow.TryReadThresholdPair("70", "90", out int warning, out int critical) &&
           warning == 70 && critical == 90,
    "valid threshold pair");
AssertTrue(!SettingsWindow.TryReadThresholdPair("90", "70", out _, out _), "invalid threshold order");

Console.WriteLine("Regression math checks passed; creating monitor service...");
using var monitor = new SystemMonitorService();
Console.WriteLine("Monitor service created; collecting baseline...");
_ = monitor.Sample();
Console.WriteLine("Baseline collected; waiting for rate interval...");
Thread.Sleep(1100);
Console.WriteLine("Collecting measured sample...");
var snapshot = monitor.Sample();
AssertTrue(snapshot.Memory.TotalBytes > 0, "physical memory is readable");
AssertTrue(snapshot.Memory.Percent is >= 0 and <= 100, "memory percent range");
AssertTrue(snapshot.Cpu.Percent is >= 0 and <= 100, "cpu percent range");
AssertTrue(snapshot.FixedStorage.ReadBytesPerSecond is null or >= 0, "disk read rate range");
AssertTrue(snapshot.Ethernet.UploadBytesPerSecond is null or >= 0, "ethernet upload range");

Console.WriteLine($"CPU: {snapshot.Cpu.Percent:0.0}% · {snapshot.Cpu.Name}");
Console.WriteLine($"Memory: {snapshot.Memory.Percent:0.0}% · {RateFormatter.FormatCapacity(snapshot.Memory.UsedBytes)} / {RateFormatter.FormatCapacity(snapshot.Memory.TotalBytes)}");
Console.WriteLine($"GPU rows: {snapshot.Gpus.Count}");
foreach (var gpu in snapshot.Gpus)
    Console.WriteLine($"  {gpu.Id} · {gpu.Name}: {gpu.Percent:0.0}% ({(gpu.UsesSharedMemory ? "shared" : "dedicated")})");
Console.WriteLine($"Fixed disk: R {RateFormatter.Format(snapshot.FixedStorage.ReadBytesPerSecond)} · W {RateFormatter.Format(snapshot.FixedStorage.WriteBytesPerSecond)}");
Console.WriteLine($"Ethernet: connected={snapshot.Ethernet.Connected}, up {RateFormatter.Format(snapshot.Ethernet.UploadBytesPerSecond)}, down {RateFormatter.Format(snapshot.Ethernet.DownloadBytesPerSecond)}");
Console.WriteLine($"Wi-Fi: {snapshot.Wifi.Name}, connected={snapshot.Wifi.Connected}, up {RateFormatter.Format(snapshot.Wifi.UploadBytesPerSecond)}, down {RateFormatter.Format(snapshot.Wifi.DownloadBytesPerSecond)}");
Console.WriteLine("All regression checks passed.");

static void AssertTrue(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException($"Assertion failed: {name}");
}

static void AssertEqual<T>(T expected, T actual, string name)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"Assertion failed: {name}. Expected {expected}, actual {actual}.");
}

static void AssertSequence<T>(IReadOnlyList<T> expected, IReadOnlyList<T> actual, string name)
{
    if (!expected.SequenceEqual(actual))
        throw new InvalidOperationException($"Assertion failed: {name}.");
}
