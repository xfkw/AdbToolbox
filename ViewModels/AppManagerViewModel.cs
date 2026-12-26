using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using AdbToolbox.Core;
using AdbToolbox.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace AdbToolbox.ViewModels;

public partial class AppManagerViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly AppIconService _iconService;
    private CancellationTokenSource? _iconCts;
    private List<AppInfo> _allApps = new();

    public ObservableCollection<AppInfo> FilteredApps { get; } = new();

    [ObservableProperty]
    private AppInfo? _selectedApp;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private int _filterMode; // 0=全部 1=用户 2=系统 3=已停用

    [ObservableProperty]
    private bool _installReplace = true;

    [ObservableProperty]
    private bool _installDowngrade = true;

    [ObservableProperty]
    private bool _installGrantPermissions = true;

    [ObservableProperty]
    private bool _applyToAllDevices;

    [ObservableProperty]
    private string _countText = "0 个应用";

    public AppManagerViewModel(MainViewModel main)
    {
        _main = main;
        _iconService = new AppIconService(main.AdbService);
        InstallReplace = main.ConfigService.Config.InstallReplace;
        InstallDowngrade = main.ConfigService.Config.InstallDowngrade;
        InstallGrantPermissions = main.ConfigService.Config.InstallGrantPermissions;
    }

    public void OnDeviceChanged(AdbDevice? device)
    {
        CancelIconLoading();
        _allApps.Clear();
        FilteredApps.Clear();
        CountText = "0 个应用";
    }

    private void CancelIconLoading()
    {
        _iconCts?.Cancel();
        _iconCts?.Dispose();
        _iconCts = null;
    }

    private void StartIconLoading(string serial, IEnumerable<AppInfo> apps)
    {
        CancelIconLoading();
        var targets = apps.Where(a => !a.HasIcon).ToList();
        if (targets.Count == 0) return;

        var cts = new CancellationTokenSource();
        _iconCts = cts;
        var ct = cts.Token;

        _ = Task.Run(async () =>
        {
            await _iconService.LoadIconsBatchAsync(
                serial,
                targets,
                (app, img) =>
                {
                    Application.Current?.Dispatcher.BeginInvoke(() => app.IconImage = img);
                },
                ct);
        }, ct);
    }

    [RelayCommand]
    public void LoadVisibleIcons()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        StartIconLoading(dev.Serial, FilteredApps.ToList());
        _main.SetStatus($"正在后台提取 {FilteredApps.Count(a => !a.HasIcon)} 个应用图标（已提取的将自动缓存）...");
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnFilterModeChanged(int value) => ApplyFilter();

    partial void OnInstallReplaceChanged(bool value)
    {
        _main.ConfigService.Config.InstallReplace = value;
        _main.ConfigService.Save();
    }

    partial void OnInstallDowngradeChanged(bool value)
    {
        _main.ConfigService.Config.InstallDowngrade = value;
        _main.ConfigService.Save();
    }

    partial void OnInstallGrantPermissionsChanged(bool value)
    {
        _main.ConfigService.Config.InstallGrantPermissions = value;
        _main.ConfigService.Save();
    }

    private void ApplyFilter()
    {
        var q = SearchText.Trim();
        var items = _allApps.Where(a =>
        {
            var matchMode = FilterMode switch
            {
                1 => a.IsThirdParty,
                2 => a.IsSystem,
                3 => a.IsDisabled,
                _ => true
            };
            if (!matchMode) return false;
            if (string.IsNullOrEmpty(q)) return true;
            return a.PackageName.Contains(q, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        FilteredApps.Clear();
        foreach (var item in items)
            FilteredApps.Add(item);

        CountText = $"{FilteredApps.Count} / {_allApps.Count} 个应用";
    }

    [RelayCommand]
    public async Task RefreshAppsAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        await _main.RunBusyAsync("正在读取应用列表...", async ct =>
        {
            _allApps = await _main.AdbService.GetPackagesAsync(dev.Serial, ct);
            ApplyFilter();
            _main.SetStatus($"已加载 {_allApps.Count} 个应用，正在后台提取用户应用图标...");
            // Auto-load cached icons for all, and extract fresh icons for third-party apps
            StartIconLoading(dev.Serial, _allApps.Where(a => a.IsThirdParty).ToList());
            foreach (var sysApp in _allApps.Where(a => a.IsSystem))
            {
                var cached = _iconService.TryLoadCachedIcon(sysApp.PackageName);
                if (cached != null) sysApp.IconImage = cached;
            }
        });
    }

    [RelayCommand]
    public async Task BrowseAndInstallApkAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        var dialog = new OpenFileDialog
        {
            Title = "选择 APK 文件（支持多选）",
            Filter = "Android 应用包 (*.apk)|*.apk",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true || dialog.FileNames.Length == 0) return;

        await InstallApksAsync(dialog.FileNames);
    }

    public async Task InstallApksAsync(string[] apkPaths)
    {
        var targets = ApplyToAllDevices
            ? _main.Devices.Where(d => d.IsOnline).ToList()
            : (_main.RequireOnlineDevice() is { } d ? new List<AdbDevice> { d } : new List<AdbDevice>());

        if (targets.Count == 0)
        {
            if (ApplyToAllDevices) _main.SetStatus("当前没有已连接的在线设备");
            return;
        }

        await _main.RunBusyAsync($"准备向 {targets.Count} 台设备安装 {apkPaths.Length} 个 APK...", async ct =>
        {
            int successCount = 0;
            int totalOps = targets.Count * apkPaths.Length;
            int step = 0;
            string lastMsg = string.Empty;

            foreach (var dev in targets)
            {
                foreach (var path in apkPaths)
                {
                    step++;
                    _main.SetStatus($"正在安装 ({step}/{totalOps}) [{dev.DisplayName}]：{Path.GetFileName(path)}");
                    var (ok, msg) = await _main.AdbService.InstallApkAsync(
                        dev.Serial, path, InstallReplace, InstallDowngrade, InstallGrantPermissions, dev.SdkInt, ct);
                    if (ok) successCount++;
                    lastMsg = msg;
                }
            }

            _main.SetStatus(totalOps == 1
                ? lastMsg
                : $"批量安装完成：成功 {successCount}/{totalOps}（最后结果：{lastMsg}）");

            if (successCount > 0 && _allApps.Count > 0 && _main.SelectedDevice is { IsOnline: true } cur)
            {
                _allApps = await _main.AdbService.GetPackagesAsync(cur.Serial, ct);
                ApplyFilter();
                StartIconLoading(cur.Serial, _allApps.Where(a => a.IsThirdParty).ToList());
            }
        });
    }

    [RelayCommand]
    public async Task LaunchAppAsync(AppInfo? app)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null || app == null) return;

        await _main.RunBusyAsync($"正在启动 {app.PackageName}...", async ct =>
        {
            var (_, msg) = await _main.AdbService.LaunchAppAsync(dev.Serial, app.PackageName, ct);
            _main.SetStatus(msg);
        });
    }

    [RelayCommand]
    public async Task ToggleDisableAppAsync(AppInfo? app)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null || app == null) return;

        await _main.RunBusyAsync(app.IsDisabled ? $"正在恢复 {app.PackageName}..." : $"正在停用 {app.PackageName}...", async ct =>
        {
            var (ok, msg) = app.IsDisabled
                ? await _main.AdbService.EnableAppAsync(dev.Serial, app.PackageName, ct)
                : await _main.AdbService.DisableAppAsync(dev.Serial, app.PackageName, ct);
            _main.SetStatus(msg);
            if (ok)
            {
                app.IsDisabled = !app.IsDisabled;
                ApplyFilter();
            }
        });
    }

    [RelayCommand]
    public async Task ForceStopAppAsync(AppInfo? app)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null || app == null) return;

        await _main.RunBusyAsync($"正在停止 {app.PackageName}...", async ct =>
        {
            var (_, msg) = await _main.AdbService.ForceStopAppAsync(dev.Serial, app.PackageName, ct);
            _main.SetStatus(msg);
        });
    }

    [RelayCommand]
    public async Task ClearAppDataAsync(AppInfo? app)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null || app == null) return;

        var res = MessageBox.Show(
            $"确定要清除【{app.PackageName}】的全部数据与缓存吗？",
            "确认清除数据",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (res != MessageBoxResult.Yes) return;

        await _main.RunBusyAsync($"正在清除 {app.PackageName} 数据...", async ct =>
        {
            var (_, msg) = await _main.AdbService.ClearAppDataAsync(dev.Serial, app.PackageName, ct);
            _main.SetStatus(msg);
        });
    }

    [RelayCommand]
    public async Task ExtractApkAsync(AppInfo? app)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null || app == null) return;

        var dialog = new SaveFileDialog
        {
            Title = "导出 APK",
            Filter = "Android 应用包 (*.apk)|*.apk",
            FileName = $"{app.PackageName}.apk"
        };
        if (dialog.ShowDialog() != true) return;

        await _main.RunBusyAsync($"正在导出 {app.PackageName}.apk ...", async ct =>
        {
            var (_, msg) = await _main.AdbService.ExtractApkAsync(dev.Serial, app, dialog.FileName, ct);
            _main.SetStatus(msg);
        });
    }

    [RelayCommand]
    public async Task UninstallAppAsync(AppInfo? app)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null || app == null) return;

        var res = MessageBox.Show(
            $"确定要卸载【{app.PackageName}】吗？",
            "确认卸载",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (res != MessageBoxResult.Yes) return;

        await _main.RunBusyAsync($"正在卸载 {app.PackageName}...", async ct =>
        {
            var (ok, msg) = await _main.AdbService.UninstallAppAsync(dev.Serial, app.PackageName, ct);
            _main.SetStatus(msg);
            if (ok)
            {
                _allApps.Remove(app);
                ApplyFilter();
            }
        });
    }

    [RelayCommand]
    public async Task ShowLaunchersAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        await _main.RunBusyAsync("正在检测桌面应用...", async ct =>
        {
            var launchers = await _main.AdbService.GetHomeLaunchersAsync(dev.Serial, ct);
            var message = string.IsNullOrWhiteSpace(launchers)
                ? "未能检测到桌面应用列表。"
                : $"检测到的桌面/Launcher：\n\n{launchers}\n\n是否打开设备上的“选择桌面”界面？";
            var choice = MessageBox.Show(message, "桌面 (Launcher) 管理", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (choice == MessageBoxResult.Yes)
            {
                await _main.AdbService.OpenLauncherChooserAsync(dev.Serial, ct);
                _main.SetStatus("已触发桌面切换/回到主页");
            }
        });
    }

    [RelayCommand]
    public void CopyPackageName(AppInfo? app)
    {
        if (app == null) return;
        Clipboard.SetText(app.PackageName);
        _main.SetStatus($"已复制包名：{app.PackageName}");
    }
}
