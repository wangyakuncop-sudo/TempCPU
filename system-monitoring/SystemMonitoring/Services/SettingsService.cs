using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using SystemMonitoring.Models;

namespace SystemMonitoring.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    // 设置文件跟随可执行文件目录（独立运行包内），整体可随目录携带
    public string DirectoryPath { get; } = AppContext.BaseDirectory;

    public string FilePath => Path.Combine(DirectoryPath, "settings.json");

    public Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Options);
                if (settings is not null)
                {
                    Normalize(settings);
                    return settings;
                }
            }
        }
        catch
        {
            // 设置损坏或不可读时使用安全默认值。
        }

        return new Settings();
    }

    public void Save(Settings settings)
    {
        try
        {
            Normalize(settings);
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
        }
        catch
        {
            // 设置写入失败不应中断监控。
        }
    }

    internal static void Normalize(Settings settings)
    {
        settings.CpuWarningThreshold = Math.Clamp(settings.CpuWarningThreshold, 1, 98);
        settings.CpuCriticalThreshold = Math.Clamp(
            settings.CpuCriticalThreshold,
            settings.CpuWarningThreshold + 1,
            100);
        settings.MemoryWarningThreshold = Math.Clamp(settings.MemoryWarningThreshold, 1, 98);
        settings.MemoryCriticalThreshold = Math.Clamp(
            settings.MemoryCriticalThreshold,
            settings.MemoryWarningThreshold + 1,
            100);
    }
}
