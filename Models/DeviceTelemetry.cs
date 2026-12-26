using CommunityToolkit.Mvvm.ComponentModel;

namespace AdbToolbox.Models;

public partial class DeviceTelemetry : ObservableObject
{
    [ObservableProperty]
    private double _cpuPercent;

    [ObservableProperty]
    private string _cpuText = "—";

    [ObservableProperty]
    private double _memoryPercent;

    [ObservableProperty]
    private string _memoryText = "—";

    [ObservableProperty]
    private double _storagePercent;

    [ObservableProperty]
    private string _storageText = "—";

    [ObservableProperty]
    private int _batteryLevel = -1;

    [ObservableProperty]
    private double _temperatureC;

    [ObservableProperty]
    private bool _isCharging;

    [ObservableProperty]
    private bool _hasBattery;

    [ObservableProperty]
    private string _batteryText = "—";

    [ObservableProperty]
    private string _batteryDetailText = "等待设备数据";

    [ObservableProperty]
    private string _uptimeText = "—";

    [ObservableProperty]
    private string _lastUpdatedText = "—";

    [ObservableProperty]
    private bool _isPolling;

    [ObservableProperty]
    private bool _hasData;

    public string CompactCpuText => HasData ? $"{CpuPercent:F0}%" : "—";
    public string CompactMemoryText => HasData ? $"{MemoryPercent:F0}%" : "—";
    public string CompactTempText => HasBattery && TemperatureC > 0 ? $"{TemperatureC:F1}°C" : "—";

    partial void OnCpuPercentChanged(double value) => OnPropertyChanged(nameof(CompactCpuText));
    partial void OnMemoryPercentChanged(double value) => OnPropertyChanged(nameof(CompactMemoryText));
    partial void OnTemperatureCChanged(double value) => OnPropertyChanged(nameof(CompactTempText));
    partial void OnHasBatteryChanged(bool value) => OnPropertyChanged(nameof(CompactTempText));
    partial void OnHasDataChanged(bool value)
    {
        OnPropertyChanged(nameof(CompactCpuText));
        OnPropertyChanged(nameof(CompactMemoryText));
    }

    public void Reset()
    {
        CpuPercent = 0;
        CpuText = "—";
        MemoryPercent = 0;
        MemoryText = "—";
        StoragePercent = 0;
        StorageText = "—";
        BatteryLevel = -1;
        TemperatureC = 0;
        IsCharging = false;
        HasBattery = false;
        BatteryText = "—";
        BatteryDetailText = "等待设备连接";
        UptimeText = "—";
        LastUpdatedText = "—";
        IsPolling = false;
        HasData = false;
    }
}
