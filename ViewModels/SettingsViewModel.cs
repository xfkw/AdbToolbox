using System.Collections.ObjectModel;
using System.Windows;
using AdbToolbox.Core;
using AdbToolbox.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace AdbToolbox.ViewModels;

public record PortProcessItem(int Pid, string ProcessName)
{
    public string Display => $"PID {Pid} — {ProcessName}";
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    [ObservableProperty]
    private string _adbPathDisplay = string.Empty;

    [ObservableProperty]
    private string _adbVersion = string.Empty;

    [ObservableProperty]
    private string _scrcpyPathDisplay = string.Empty;

    [ObservableProperty]
    private int _scanPort = 5555;

    [ObservableProperty]
    private int _themeModeIndex; // 0=夜间 1=白天 2=跟随系统

    private bool _suppressThemeChange;

    // About & Online Update
    public string AppVersionText => UpdateService.CurrentVersionText;
    public string AuthorName => UpdateService.RepoOwner;
    public string RepoUrl => UpdateService.RepoUrl;

    [ObservableProperty]
    private string _updateStatusText = "点击「检查更新」获取 GitHub 最新版本";

    [ObservableProperty]
    private string _updateReleaseNotes = string.Empty;

    [ObservableProperty]
    private bool _hasUpdateAvailable;

    [ObservableProperty]
    private bool _isCheckingUpdate;

    [ObservableProperty]
    private bool _isDownloadingUpdate;

    [ObservableProperty]
    private double _downloadProgress;

    private UpdateCheckResult? _latestUpdate;

    [ObservableProperty]
    private bool _cleanupChildrenOnExit = true;

    [ObservableProperty]
    private string _portStatusText = "点击“检测 5037 端口”查看是否有冲突进程";

    [ObservableProperty]
    private string _newDeviceName = string.Empty;

    [ObservableProperty]
    private string _newDeviceAddress = string.Empty;

    public ObservableCollection<PortProcessItem> PortOccupiers { get; } = new();

    public SettingsViewModel(MainViewModel main)
    {
        _main = main;
        ScanPort = main.ConfigService.Config.ScanPort;
        CleanupChildrenOnExit = main.ConfigService.Config.CleanupChildrenOnExit;
        SyncThemeIndexFromConfig();
    }

    public void SyncThemeIndexFromConfig()
    {
        _suppressThemeChange = true;
        ThemeModeIndex = _main.ConfigService.Config.ThemeMode switch
        {
            "Light" => 1,
            "Auto" => 2,
            _ => 0
        };
        _suppressThemeChange = false;
    }

    partial void OnThemeModeIndexChanged(int value)
    {
        if (_suppressThemeChange) return;
        var mode = value switch
        {
            1 => "Light",
            2 => "Auto",
            _ => "Dark"
        };
        _main.ApplyAndNotifyTheme(mode, save: true);
    }

    public async Task RefreshToolInfoAsync()
    {
        AdbPathDisplay = _main.AdbService.AdbPath ?? "未检测到（请手动指定或放入 tools\\）";
        ScrcpyPathDisplay = _main.ScrcpyService.ScrcpyPath ?? "未检测到（如需投屏，请放入 tools\\scrcpy\\ 或指定路径）";
        AdbVersion = await _main.AdbService.GetVersionAsync();
    }

    partial void OnScanPortChanged(int value)
    {
        if (value is > 0 and <= 65535)
        {
            _main.ConfigService.Config.ScanPort = value;
            _main.ConfigService.Save();
        }
    }

    partial void OnCleanupChildrenOnExitChanged(bool value)
    {
        _main.ConfigService.Config.CleanupChildrenOnExit = value;
        _main.ConfigService.Save();
    }

    [RelayCommand]
    public async Task BrowseAdbAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择 adb.exe",
            Filter = "adb.exe|adb.exe|可执行文件 (*.exe)|*.exe"
        };
        if (dialog.ShowDialog() != true) return;
        _main.ConfigService.Config.AdbPath = dialog.FileName;
        _main.ConfigService.Save();
        await RefreshToolInfoAsync();
        _main.SetStatus("已更新 adb.exe 路径");
    }

    [RelayCommand]
    public async Task BrowseScrcpyAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择 scrcpy.exe",
            Filter = "scrcpy.exe|scrcpy.exe|可执行文件 (*.exe)|*.exe"
        };
        if (dialog.ShowDialog() != true) return;
        _main.ConfigService.Config.ScrcpyPath = dialog.FileName;
        _main.ConfigService.Save();
        await RefreshToolInfoAsync();
        _main.SetStatus("已更新 scrcpy.exe 路径");
    }

    [RelayCommand]
    public async Task CheckPort5037Async()
    {
        var list = await _main.AdbService.FindPort5037OccupiersAsync();
        PortOccupiers.Clear();
        foreach (var item in list)
            PortOccupiers.Add(new PortProcessItem(item.Pid, item.ProcessName));

        PortStatusText = list.Count == 0
            ? "当前 5037 端口未被占用"
            : $"发现 {list.Count} 个进程正在监听 5037 端口";
    }

    [RelayCommand]
    public async Task KillPortProcessAsync(PortProcessItem? item)
    {
        if (item == null) return;
        if (_main.AdbService.KillProcessById(item.Pid, out var err))
        {
            _main.SetStatus($"已结束进程 PID {item.Pid} ({item.ProcessName})");
            await CheckPort5037Async();
        }
        else
        {
            _main.SetStatus($"结束进程失败：{err}");
        }
    }

    [RelayCommand]
    public void AddSavedDevice()
    {
        if (string.IsNullOrWhiteSpace(NewDeviceAddress))
        {
            _main.SetStatus("请输入设备 IP:端口");
            return;
        }
        var addr = NewDeviceAddress.Trim();
        if (!addr.Contains(':')) addr += ":5555";
        _main.ConfigService.UpsertSavedDevice(addr, NewDeviceName.Trim());
        _main.ReloadSavedDevices();
        NewDeviceName = string.Empty;
        NewDeviceAddress = string.Empty;
        _main.SetStatus("已添加到常用设备簿");
    }

    [RelayCommand]
    public void RemoveSavedDevice(SavedDevice? device)
    {
        if (device == null) return;
        _main.ConfigService.Config.SavedDevices.Remove(device);
        _main.ConfigService.Save();
        _main.ReloadSavedDevices();
    }

    [RelayCommand]
    public async Task CheckUpdateAsync()
    {
        if (IsCheckingUpdate) return;
        IsCheckingUpdate = true;
        UpdateStatusText = "正在检查 GitHub 最新版本...";
        HasUpdateAvailable = false;
        UpdateReleaseNotes = string.Empty;

        try
        {
            var res = await UpdateService.CheckForUpdateAsync();
            _latestUpdate = res;
            if (!string.IsNullOrEmpty(res.Error))
            {
                UpdateStatusText = res.Error;
                return;
            }

            if (res.HasUpdate)
            {
                HasUpdateAvailable = true;
                UpdateStatusText = $"发现新版本 {res.LatestVersion}（当前 {res.CurrentVersion}）";
                UpdateReleaseNotes = res.ReleaseNotes;
                _main.SetStatus($"发现新版本 {res.LatestVersion}，可前往「设置与排错」一键更新");
            }
            else
            {
                UpdateStatusText = $"当前已是最新版本（{res.CurrentVersion}）";
            }
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    [RelayCommand]
    public async Task DownloadAndUpdateAsync()
    {
        if (_latestUpdate == null || !_latestUpdate.HasUpdate || IsDownloadingUpdate) return;

        if (string.IsNullOrEmpty(_latestUpdate.DownloadUrl))
        {
            UpdateService.OpenUrl(_latestUpdate.ReleasePageUrl);
            return;
        }

        var confirm = MessageBox.Show(
            $"发现新版本 {_latestUpdate.LatestVersion}，是否立即下载并自动重启更新？",
            "确认在线更新",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);
        if (confirm != MessageBoxResult.Yes) return;

        IsDownloadingUpdate = true;
        DownloadProgress = 0;
        UpdateStatusText = "正在下载更新包...";

        var progress = new Progress<double>(p =>
        {
            DownloadProgress = p;
            UpdateStatusText = $"正在下载更新包... {p:F0}%";
        });

        var (ok, msg) = await UpdateService.DownloadAndApplyUpdateAsync(_latestUpdate.DownloadUrl, progress);
        UpdateStatusText = msg;
        if (!ok)
            IsDownloadingUpdate = false;
    }

    [RelayCommand]
    public void OpenGitHub()
    {
        var url = _latestUpdate?.ReleasePageUrl ?? RepoUrl;
        UpdateService.OpenUrl(url);
    }
}
