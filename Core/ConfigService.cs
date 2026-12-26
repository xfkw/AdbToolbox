using System.IO;
using System.Text.Json;
using AdbToolbox.Models;

namespace AdbToolbox.Core;

public class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string ConfigPath { get; }

    public AppConfig Config { get; private set; }

    public ConfigService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AdbToolbox");
        Directory.CreateDirectory(dir);
        ConfigPath = Path.Combine(dir, "config.json");
        Config = Load();
    }

    private AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (cfg != null)
                {
                    if (cfg.Snippets.Count == 0)
                        cfg.Snippets = CreateDefaultSnippets();
                    return cfg;
                }
            }
        }
        catch
        {
            // Fallback to default config if file is corrupted
        }

        var defaultConfig = new AppConfig
        {
            Snippets = CreateDefaultSnippets()
        };
        Save(defaultConfig);
        return defaultConfig;
    }

    public void Save(AppConfig? config = null)
    {
        if (config != null) Config = config;
        var dir = Path.GetDirectoryName(ConfigPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(Config, JsonOptions);
        File.WriteAllText(ConfigPath, json);
    }

    public void UpsertSavedDevice(string address, string? name = null, string? deviceType = null)
    {
        address = address.Trim();
        if (string.IsNullOrEmpty(address)) return;

        var existing = Config.SavedDevices.FirstOrDefault(
            d => string.Equals(d.Address, address, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            if (!string.IsNullOrWhiteSpace(name)) existing.Name = name.Trim();
            if (!string.IsNullOrWhiteSpace(deviceType)) existing.DeviceType = deviceType.Trim();
            existing.LastConnected = DateTime.Now;
        }
        else
        {
            Config.SavedDevices.Add(new SavedDevice
            {
                Address = address,
                Name = string.IsNullOrWhiteSpace(name) ? address : name.Trim(),
                DeviceType = string.IsNullOrWhiteSpace(deviceType) ? "TV/盒子" : deviceType.Trim(),
                LastConnected = DateTime.Now
            });
        }

        Save();
    }

    public static List<CommandSnippet> CreateDefaultSnippets() => new()
    {
        new() { Name = "查看分辨率/DPI", Command = "wm size && wm density", IsShell = true, Category = "显示" },
        new() { Name = "恢复默认分辨率/DPI", Command = "wm size reset && wm density reset", IsShell = true, Category = "显示" },
        new() { Name = "查看设备 IP", Command = "ip -f inet addr show", IsShell = true, Category = "网络" },
        new() { Name = "查看系统属性", Command = "getprop ro.product.manufacturer && getprop ro.product.model && getprop ro.build.version.release && getprop ro.build.version.sdk", IsShell = true, Category = "系统" },
        new() { Name = "查看存储空间", Command = "df -h /data /sdcard", IsShell = true, Category = "系统" },
        new() { Name = "查看内存信息", Command = "cat /proc/meminfo | head -n 5", IsShell = true, Category = "系统" },
        new() { Name = "打开系统设置 (TV通用)", Command = "am start -a android.settings.SETTINGS", IsShell = true, Category = "TV/盒子" },
        new() { Name = "打开开发者选项", Command = "am start -a android.settings.APPLICATION_DEVELOPMENT_SETTINGS", IsShell = true, Category = "调试" },
        new() { Name = "查看当前默认桌面", Command = "cmd package resolve-activity --brief -c android.intent.category.HOME -a android.intent.action.MAIN", IsShell = true, Category = "TV/盒子" },
        new() { Name = "重启系统", Command = "reboot", IsShell = true, Category = "系统" }
    };
}
