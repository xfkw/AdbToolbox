using System.Collections.ObjectModel;
using System.Windows;
using AdbToolbox.Core;
using AdbToolbox.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdbToolbox.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public ConfigService ConfigService { get; }
    public AdbService AdbService { get; }
    public ScrcpyService ScrcpyService { get; }

    public QuickWorkbenchViewModel QuickVm { get; }
    public ScreenControlViewModel ScreenVm { get; }
    public AppManagerViewModel AppVm { get; }
    public FileManagerViewModel FileVm { get; }
    public ConsoleLogcatViewModel ConsoleVm { get; }
    public SettingsViewModel SettingsVm { get; }

    public ObservableCollection<AdbDevice> Devices { get; } = new();
    public ObservableCollection<SavedDevice> SavedDevices { get; } = new();
    public ObservableCollection<string> ScanResults { get; } = new();

    public DeviceTelemetry Telemetry { get; } = new();

    [ObservableProperty]
    private bool _isLiveMonitorEnabled = true;

    public string LiveMonitorLabel => IsLiveMonitorEnabled ? "实时" : "已暂停";

    public string ThemeButtonLabel => ThemeManager.IsDarkActive ? "☀ 白天" : "🌙 夜间";

    [ObservableProperty]
    private AdbDevice? _selectedDevice;

    [ObservableProperty]
    private int _selectedTabIndex;

    [ObservableProperty]
    private string _wirelessAddress = string.Empty;

    [ObservableProperty]
    private string _pairCode = string.Empty;

    [ObservableProperty]
    private bool _isScanPopupOpen;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _scanProgressText = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "就绪";

    [ObservableProperty]
    private string _localLanIp = string.Empty;

    private CancellationTokenSource? _activeCts;
    private CancellationTokenSource? _telemetryCts;
    private CpuSample? _lastCpuSample;
    private bool _isWindowMinimized;

    public MainViewModel()
    {
        ConfigService = new ConfigService();
        AdbService = new AdbService(ConfigService);
        ScrcpyService = new ScrcpyService(ConfigService);

        QuickVm = new QuickWorkbenchViewModel(this);
        ScreenVm = new ScreenControlViewModel(this);
        AppVm = new AppManagerViewModel(this);
        FileVm = new FileManagerViewModel(this);
        ConsoleVm = new ConsoleLogcatViewModel(this);
        SettingsVm = new SettingsViewModel(this);

        ReloadSavedDevices();
        LocalLanIp = LanScanner.GetBestLocalLanIp();
        ApplyAndNotifyTheme(ConfigService.Config.ThemeMode, save: false);
    }

    [RelayCommand]
    public void RefreshLocalLanIp()
    {
        LocalLanIp = LanScanner.GetBestLocalLanIp();
        QuickVm.FillLocalProxyIp();
        SetStatus($"已重新识别本机局域网 IP：{LocalLanIp}");
    }

    [RelayCommand]
    public void CopyLocalLanIp()
    {
        if (string.IsNullOrWhiteSpace(LocalLanIp))
            LocalLanIp = LanScanner.GetBestLocalLanIp();
        Clipboard.SetText(LocalLanIp);
        SetStatus($"已复制本机局域网 IP：{LocalLanIp}");
    }

    public void ApplyAndNotifyTheme(string mode, bool save = true)
    {
        ThemeManager.ApplyTheme(mode);
        if (save)
        {
            ConfigService.Config.ThemeMode = mode;
            ConfigService.Save();
        }
        OnPropertyChanged(nameof(ThemeButtonLabel));
        SettingsVm.SyncThemeIndexFromConfig();
    }

    [RelayCommand]
    public void ToggleTheme()
    {
        var next = ThemeManager.IsDarkActive ? "Light" : "Dark";
        ApplyAndNotifyTheme(next, save: true);
        SetStatus(ThemeManager.IsDarkActive ? "已切换至夜间模式 (Dark)" : "已切换至白天模式 (Light)");
    }

    public async Task InitializeAsync()
    {
        await SettingsVm.RefreshToolInfoAsync();
        await ScreenVm.RefreshScrcpyStatusAsync();
        if (AdbService.IsAdbAvailable)
        {
            await RefreshDevicesAsync();
        }
        else
        {
            SetStatus("未检测到 adb.exe，请前往“设置”指定路径");
        }

        // Silent background update check after startup
        _ = Task.Run(async () =>
        {
            await Task.Delay(3000).ConfigureAwait(false);
            var res = await UpdateService.CheckForUpdateAsync().ConfigureAwait(false);
            if (res.HasUpdate)
            {
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    SetStatus($"发现新版本 {res.LatestVersion}，可前往「设置与排错」一键在线更新");
                });
            }
        });
    }

    public void ReloadSavedDevices()
    {
        SavedDevices.Clear();
        foreach (var d in ConfigService.Config.SavedDevices.OrderByDescending(x => x.LastConnected))
            SavedDevices.Add(d);
    }

    public void SetStatus(string msg) => StatusMessage = msg;

    public async Task RunBusyAsync(string statusText, Func<CancellationToken, Task> action)
    {
        if (IsBusy)
        {
            SetStatus("当前有任务正在执行，请稍候或点击取消");
            return;
        }

        _activeCts = new CancellationTokenSource();
        IsBusy = true;
        SetStatus(statusText);

        try
        {
            await action(_activeCts.Token);
        }
        catch (OperationCanceledException)
        {
            SetStatus("操作已取消");
        }
        catch (Exception ex)
        {
            SetStatus($"错误：{ex.Message}");
        }
        finally
        {
            IsBusy = false;
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }

    public AdbDevice? RequireOnlineDevice()
    {
        if (SelectedDevice == null)
        {
            SetStatus("请先连接并选择一台设备");
            return null;
        }
        if (!SelectedDevice.IsOnline)
        {
            SetStatus($"当前设备状态为【{SelectedDevice.StateText}】，请在设备上允许 USB 调试或检查连接");
            return null;
        }
        return SelectedDevice;
    }

    partial void OnSelectedDeviceChanged(AdbDevice? value)
    {
        QuickVm.OnDeviceChanged(value);
        AppVm.OnDeviceChanged(value);
        FileVm.OnDeviceChanged(value);
        ConsoleVm.OnDeviceChanged(value);

        _lastCpuSample = null;
        Telemetry.Reset();

        if (value is { IsOnline: true })
        {
            _ = LoadDetailsSafeAsync(value);
            RestartTelemetryLoop();
        }
        else
        {
            StopTelemetryLoop();
        }
    }

    partial void OnIsLiveMonitorEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(LiveMonitorLabel));
        if (value && SelectedDevice is { IsOnline: true })
            RestartTelemetryLoop();
        else
            StopTelemetryLoop();
    }

    public void SetWindowMinimized(bool minimized) => _isWindowMinimized = minimized;

    [RelayCommand]
    public void ToggleLiveMonitor() => IsLiveMonitorEnabled = !IsLiveMonitorEnabled;

    public void StopTelemetryLoop()
    {
        _telemetryCts?.Cancel();
        _telemetryCts?.Dispose();
        _telemetryCts = null;
        Telemetry.IsPolling = false;
    }

    private void RestartTelemetryLoop()
    {
        StopTelemetryLoop();
        if (!IsLiveMonitorEnabled || SelectedDevice is not { IsOnline: true }) return;

        var device = SelectedDevice;
        var cts = new CancellationTokenSource();
        _telemetryCts = cts;
        var ct = cts.Token;
        Telemetry.IsPolling = true;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(150, ct).ConfigureAwait(false);
                await PollTelemetryOnceAsync(device, ct).ConfigureAwait(false);

                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2.5));
                while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    if (_isWindowMinimized || !device.IsOnline) continue;
                    await PollTelemetryOnceAsync(device, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped cleanly
            }
            catch
            {
                // Ignore transient polling failures
            }
        }, ct);
    }

    private async Task PollTelemetryOnceAsync(AdbDevice device, CancellationToken ct)
    {
        if (!AdbService.IsAdbAvailable || !device.IsOnline) return;
        TelemetrySnapshot? snap;
        try
        {
            snap = await AdbService.GetTelemetryAsync(device.Serial, _lastCpuSample, ct).ConfigureAwait(false);
        }
        catch
        {
            return;
        }
        if (snap == null || ct.IsCancellationRequested) return;

        _lastCpuSample = snap.NextCpuSample;
        var app = Application.Current;
        if (app == null) return;

        await app.Dispatcher.InvokeAsync(() =>
        {
            if (ct.IsCancellationRequested || SelectedDevice?.Serial != device.Serial) return;

            if (snap.HasCpuDelta)
            {
                Telemetry.CpuPercent = snap.CpuPercent;
                Telemetry.CpuText = $"{snap.CpuPercent:F0}%";
            }
            Telemetry.MemoryPercent = snap.MemoryPercent;
            Telemetry.MemoryText = snap.MemoryText;
            Telemetry.StoragePercent = snap.StoragePercent;
            Telemetry.StorageText = snap.StorageText;
            Telemetry.HasBattery = snap.HasBattery;
            Telemetry.BatteryLevel = snap.BatteryLevel;
            Telemetry.TemperatureC = snap.TemperatureC;
            Telemetry.IsCharging = snap.IsCharging;
            Telemetry.UptimeText = snap.UptimeText;

            if (snap.HasBattery)
            {
                var chargeTag = snap.IsCharging ? " ⚡" : "";
                Telemetry.BatteryText = $"{snap.BatteryLevel}%{chargeTag}";
                Telemetry.BatteryDetailText = snap.TemperatureC > 0
                    ? $"温度 {snap.TemperatureC:F1}°C · 运行 {snap.UptimeText}"
                    : $"运行 {snap.UptimeText}";
            }
            else
            {
                Telemetry.BatteryText = "AC 供电";
                Telemetry.BatteryDetailText = $"TV/盒子模式 · 运行 {snap.UptimeText}";
            }

            device.BatteryLevel = snap.HasBattery ? snap.BatteryLevel : -1;
            Telemetry.LastUpdatedText = DateTime.Now.ToString("HH:mm:ss");
            Telemetry.HasData = true;
        });
    }

    private async Task LoadDetailsSafeAsync(AdbDevice device)
    {
        try
        {
            await AdbService.PopulateDeviceDetailsAsync(device);
            QuickVm.SyncDisplayParams(device);
        }
        catch
        {
            // Ignore transient detail fetch failures
        }
    }

    [RelayCommand]
    public void CancelCurrentTask()
    {
        _activeCts?.Cancel();
        SetStatus("正在取消...");
    }

    [RelayCommand]
    public async Task RefreshDevicesAsync()
    {
        LocalLanIp = LanScanner.GetBestLocalLanIp();
        if (!AdbService.IsAdbAvailable)
        {
            SetStatus("未找到 adb.exe");
            return;
        }

        await RunBusyAsync("正在刷新设备列表...", async ct =>
        {
            var prevSerial = SelectedDevice?.Serial;
            var list = await AdbService.GetDevicesAsync(ct);

            Devices.Clear();
            foreach (var d in list)
                Devices.Add(d);

            if (Devices.Count > 0)
            {
                SelectedDevice = Devices.FirstOrDefault(d => d.Serial == prevSerial) ?? Devices[0];
                SetStatus($"已发现 {Devices.Count} 台设备");
            }
            else
            {
                SelectedDevice = null;
                SetStatus("未检测到设备，请插入 USB 或通过无线 IP 连接");
            }
        });
    }

    [RelayCommand]
    public async Task ConnectWirelessAsync(string? address = null)
    {
        var target = string.IsNullOrWhiteSpace(address) ? WirelessAddress : address;
        if (string.IsNullOrWhiteSpace(target))
        {
            SetStatus("请输入设备 IP 或 IP:端口（如 192.168.1.100:5555）");
            return;
        }

        await RunBusyAsync($"正在连接 {target} ...", async ct =>
        {
            var (ok, msg) = await AdbService.ConnectWirelessAsync(target, ct);
            SetStatus(msg);
            if (ok)
            {
                IsScanPopupOpen = false;
                ReloadSavedDevices();
                var list = await AdbService.GetDevicesAsync(ct);
                Devices.Clear();
                foreach (var d in list) Devices.Add(d);
                var normalized = target.Contains(':') ? target.Trim() : $"{target.Trim()}:5555";
                SelectedDevice = Devices.FirstOrDefault(d => d.Serial == normalized) ?? Devices.FirstOrDefault();
            }
        });
    }

    [RelayCommand]
    public async Task PairWirelessAsync()
    {
        if (string.IsNullOrWhiteSpace(WirelessAddress) || string.IsNullOrWhiteSpace(PairCode))
        {
            SetStatus("请输入配对 IP:端口 以及 6 位配对码");
            return;
        }

        await RunBusyAsync($"正在配对 {WirelessAddress} ...", async ct =>
        {
            var (_, msg) = await AdbService.PairWirelessAsync(WirelessAddress, PairCode, ct);
            SetStatus(msg);
        });
    }

    [RelayCommand]
    public async Task DisconnectCurrentAsync()
    {
        if (SelectedDevice is not { IsWireless: true })
        {
            SetStatus("仅无线设备支持断开连接");
            return;
        }

        var serial = SelectedDevice.Serial;
        await RunBusyAsync($"正在断开 {serial} ...", async ct =>
        {
            await AdbService.DisconnectAsync(serial, ct);
            var list = await AdbService.GetDevicesAsync(ct);
            Devices.Clear();
            foreach (var d in list) Devices.Add(d);
            SelectedDevice = Devices.FirstOrDefault();
            SetStatus($"已断开 {serial}");
        });
    }

    [RelayCommand]
    public async Task SwitchUsbToWifiAsync()
    {
        var dev = RequireOnlineDevice();
        if (dev == null) return;
        if (dev.IsWireless)
        {
            SetStatus("当前设备已经是无线连接");
            return;
        }

        await RunBusyAsync("正在为 USB 设备开启无线调试...", async ct =>
        {
            await AdbService.PopulateDeviceDetailsAsync(dev, ct);
            var (ok, msg) = await AdbService.EnableTcpipAsync(dev.Serial, 5555, ct);
            if (!ok)
            {
                SetStatus(msg);
                return;
            }

            if (!string.IsNullOrWhiteSpace(dev.IpAddress))
            {
                await Task.Delay(1000, ct);
                var target = $"{dev.IpAddress}:5555";
                var (cok, cmsg) = await AdbService.ConnectWirelessAsync(target, ct);
                SetStatus(cok ? $"已切换到无线调试：{target}（现在可拔掉数据线）" : cmsg);
                if (cok)
                {
                    ReloadSavedDevices();
                    var list = await AdbService.GetDevicesAsync(ct);
                    Devices.Clear();
                    foreach (var d in list) Devices.Add(d);
                    SelectedDevice = Devices.FirstOrDefault(d => d.Serial == target) ?? Devices.FirstOrDefault();
                }
            }
            else
            {
                SetStatus("已开启 5555 端口，但未能自动获取设备 IP，请手动输入连接。");
            }
        });
    }

    [RelayCommand]
    public async Task RestartAdbAsync()
    {
        await RunBusyAsync("正在重启 ADB 服务...", async ct =>
        {
            var (ok, msg) = await AdbService.RestartServerAsync(ct);
            if (!ok)
            {
                SetStatus(msg);
                return;
            }

            var list = await AdbService.GetDevicesAsync(ct);
            Devices.Clear();
            foreach (var d in list) Devices.Add(d);
            SelectedDevice = Devices.FirstOrDefault();
            SetStatus($"ADB 服务已重启，当前发现 {Devices.Count} 台设备");
        });
    }

    [RelayCommand]
    public void OpenLanScan()
    {
        LocalLanIp = LanScanner.GetBestLocalLanIp();
        IsScanPopupOpen = !IsScanPopupOpen;
    }

    [RelayCommand]
    public async Task ScanLanAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        ScanResults.Clear();
        var port = ConfigService.Config.ScanPort <= 0 ? 5555 : ConfigService.Config.ScanPort;
        ScanProgressText = $"正在扫描局域网 {port} 端口...";

        try
        {
            var progress = new Progress<(int Done, int Total, string? Found)>(p =>
            {
                ScanProgressText = $"扫描中：{p.Done}/{p.Total}";
                if (p.Found != null && !ScanResults.Contains(p.Found))
                    ScanResults.Add(p.Found);
            });

            var found = await LanScanner.ScanPortAsync(port, 400, progress);
            ScanProgressText = found.Count > 0
                ? $"扫描完成，发现 {found.Count} 台开放 {port} 端口的设备"
                : $"扫描完成，未发现开放 {port} 端口的设备";
        }
        catch (Exception ex)
        {
            ScanProgressText = $"扫描失败：{ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    public async Task HandleDroppedFilesAsync(string[] files)
    {
        if (files.Length == 0) return;

        var apks = files.Where(f => f.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (apks.Length > 0)
        {
            await AppVm.InstallApksAsync(apks);
            return;
        }

        if (SelectedTabIndex == 3)
        {
            await FileVm.UploadFilesAsync(files);
        }
        else
        {
            SetStatus("拖入 .apk 可直接安装；切换到“文件互传”页面可拖入任意文件上传");
        }
    }
}
