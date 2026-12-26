using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using AdbToolbox.Core;
using AdbToolbox.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace AdbToolbox.ViewModels;

public partial class QuickWorkbenchViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    [ObservableProperty]
    private string _foregroundPackage = "—";

    [ObservableProperty]
    private string _foregroundActivity = "—";

    [ObservableProperty]
    private string _textToSend = string.Empty;

    [ObservableProperty]
    private string _proxyAddress = string.Empty;

    [ObservableProperty]
    private bool _isKeyboardCaptureEnabled;

    [ObservableProperty]
    private bool _isRecording;

    [ObservableProperty]
    private bool _layoutBoundsEnabled;

    [ObservableProperty]
    private bool _showTouchesEnabled;

    [ObservableProperty]
    private bool _pointerLocationEnabled;

    [ObservableProperty]
    private bool _stayAwakeEnabled;

    [ObservableProperty]
    private string _targetResolution = string.Empty;

    [ObservableProperty]
    private string _targetDpi = string.Empty;

    public QuickWorkbenchViewModel(MainViewModel main)
    {
        _main = main;
        ProxyAddress = $"{AdbService.GetLocalLanIp()}:8888";
    }

    public void OnDeviceChanged(AdbDevice? device)
    {
        if (device == null)
        {
            ForegroundPackage = "—";
            ForegroundActivity = "—";
            TargetResolution = string.Empty;
            TargetDpi = string.Empty;
        }
        else
        {
            SyncDisplayParams(device);
        }
    }

    public void SyncDisplayParams(AdbDevice device)
    {
        if (!string.IsNullOrWhiteSpace(device.Resolution))
            TargetResolution = device.Resolution;
        if (device.Dpi > 0)
            TargetDpi = device.Dpi.ToString();
    }

    [RelayCommand]
    public async Task ApplyResolutionAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        await _main.RunBusyAsync($"正在修改分辨率为 {TargetResolution}...", async ct =>
        {
            var (ok, msg) = await _main.AdbService.SetResolutionAsync(dev.Serial, TargetResolution, ct);
            _main.SetStatus(msg);
            if (ok) dev.Resolution = TargetResolution.Trim();
        });
    }

    [RelayCommand]
    public async Task ResetResolutionAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        await _main.RunBusyAsync("正在恢复默认分辨率...", async ct =>
        {
            var (ok, msg) = await _main.AdbService.ResetResolutionAsync(dev.Serial, ct);
            _main.SetStatus(msg);
            if (ok)
            {
                await _main.AdbService.PopulateDeviceDetailsAsync(dev, ct);
                SyncDisplayParams(dev);
            }
        });
    }

    [RelayCommand]
    public async Task ApplyDpiAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        if (!int.TryParse(TargetDpi.Trim(), out var dpi))
        {
            _main.SetStatus("请输入有效的数字 DPI（例如 320、240、160）");
            return;
        }
        await _main.RunBusyAsync($"正在修改 DPI 为 {dpi}...", async ct =>
        {
            var (ok, msg) = await _main.AdbService.SetDpiAsync(dev.Serial, dpi, ct);
            _main.SetStatus(msg);
            if (ok) dev.Dpi = dpi;
        });
    }

    [RelayCommand]
    public async Task ResetDpiAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        await _main.RunBusyAsync("正在恢复默认 DPI...", async ct =>
        {
            var (ok, msg) = await _main.AdbService.ResetDpiAsync(dev.Serial, ct);
            _main.SetStatus(msg);
            if (ok)
            {
                await _main.AdbService.PopulateDeviceDetailsAsync(dev, ct);
                SyncDisplayParams(dev);
            }
        });
    }

    [RelayCommand]
    public void LaunchScrcpy(string presetName)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        var preset = presetName switch
        {
            "ScreenOff" => ScrcpyPreset.ScreenOff,
            "TvCompatible" => ScrcpyPreset.TvCompatible,
            "HighQuality" => ScrcpyPreset.HighQuality,
            _ => ScrcpyPreset.Regular
        };

        var (_, msg) = _main.ScrcpyService.Launch(dev.Serial, preset, dev.DisplayName);
        _main.SetStatus(msg);
    }

    [RelayCommand]
    public async Task ScreenshotToClipboardAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        await _main.RunBusyAsync("正在截取设备屏幕...", async ct =>
        {
            var (ok, bytes, err) = await _main.AdbService.CaptureScreenshotAsync(dev.Serial, ct);
            if (!ok)
            {
                _main.SetStatus(err);
                return;
            }

            Application.Current.Dispatcher.Invoke(() =>
            {
                using var ms = new MemoryStream(bytes);
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = ms;
                img.EndInit();
                img.Freeze();
                Clipboard.SetImage(img);
            });
            _main.SetStatus("截图已复制到剪贴板，可直接 Ctrl+V 粘贴");
        });
    }

    [RelayCommand]
    public async Task ScreenshotSaveFileAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        var dialog = new SaveFileDialog
        {
            Title = "保存截图",
            Filter = "PNG 图片 (*.png)|*.png",
            FileName = $"screenshot_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };
        if (dialog.ShowDialog() != true) return;

        await _main.RunBusyAsync("正在截取并保存屏幕...", async ct =>
        {
            var (ok, bytes, err) = await _main.AdbService.CaptureScreenshotAsync(dev.Serial, ct);
            if (!ok)
            {
                _main.SetStatus(err);
                return;
            }

            await File.WriteAllBytesAsync(dialog.FileName, bytes, ct);
            _main.SetStatus($"截图已保存到：{dialog.FileName}");
        });
    }

    [RelayCommand]
    public async Task ToggleScreenRecordAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        if (!IsRecording)
        {
            try
            {
                _main.AdbService.StartScreenRecord(dev.Serial);
                IsRecording = true;
                _main.SetStatus("正在录屏中... 再次点击“停止录屏”保存 MP4");
            }
            catch (Exception ex)
            {
                _main.SetStatus($"启动录屏失败：{ex.Message}");
            }
        }
        else
        {
            var dialog = new SaveFileDialog
            {
                Title = "保存录屏",
                Filter = "MP4 视频 (*.mp4)|*.mp4",
                FileName = $"record_{DateTime.Now:yyyyMMdd_HHmmss}.mp4"
            };
            var savePath = dialog.ShowDialog() == true
                ? dialog.FileName
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), $"record_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");

            IsRecording = false;
            await _main.RunBusyAsync("正在停止录屏并拉取文件...", async ct =>
            {
                var (_, msg) = await _main.AdbService.StopScreenRecordAndPullAsync(dev.Serial, savePath, ct);
                _main.SetStatus(msg);
            });
        }
    }

    [RelayCommand]
    public async Task SendKeyAsync(string keyCodeStr)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        if (!int.TryParse(keyCodeStr, out var keyCode)) return;

        var res = await _main.AdbService.SendKeyEventAsync(dev.Serial, keyCode);
        if (!res.Success)
            _main.SetStatus(AdbService.TranslateError(res.CombinedOutput));
    }

    [RelayCommand]
    public async Task SendTextAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        var text = TextToSend;
        await _main.RunBusyAsync("正在发送文本到设备焦点...", async ct =>
        {
            var (ok, msg) = await _main.AdbService.SendTextAsync(dev.Serial, text, ct);
            _main.SetStatus(msg);
            if (ok) TextToSend = string.Empty;
        });
    }

    [RelayCommand]
    public async Task RefreshForegroundAppAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        await _main.RunBusyAsync("正在获取前台应用...", async ct =>
        {
            var (pkg, act, _) = await _main.AdbService.GetForegroundAppAsync(dev.Serial, ct);
            if (!string.IsNullOrEmpty(pkg))
            {
                ForegroundPackage = pkg;
                ForegroundActivity = string.IsNullOrEmpty(act) ? "—" : act;
                _main.SetStatus($"前台应用：{pkg}");
            }
            else
            {
                ForegroundPackage = "未识别";
                ForegroundActivity = "—";
                _main.SetStatus("未能解析前台应用信息");
            }
        });
    }

    [RelayCommand]
    public void CopyForegroundPackage()
    {
        if (string.IsNullOrWhiteSpace(ForegroundPackage) || ForegroundPackage == "—") return;
        Clipboard.SetText(ForegroundPackage);
        _main.SetStatus($"已复制包名：{ForegroundPackage}");
    }

    [RelayCommand]
    public void CopyForegroundActivity()
    {
        if (string.IsNullOrWhiteSpace(ForegroundActivity) || ForegroundActivity == "—") return;
        Clipboard.SetText(ForegroundActivity);
        _main.SetStatus($"已复制 Activity：{ForegroundActivity}");
    }

    [RelayCommand]
    public async Task RebootAsync(string mode)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        var label = mode switch
        {
            "recovery" => "Recovery",
            "bootloader" => "Bootloader/Fastboot",
            _ => "正常重启"
        };

        var confirm = MessageBox.Show(
            $"确定要将设备【{dev.DisplayName}】重启到 {label} 吗？",
            "确认重启",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        await _main.RunBusyAsync($"正在重启到 {label}...", async ct =>
        {
            var res = await _main.AdbService.RebootAsync(dev.Serial, mode, ct);
            _main.SetStatus(res.Success ? $"已发送重启指令：{label}" : AdbService.TranslateError(res.CombinedOutput));
        });
    }

    [RelayCommand]
    public async Task SetProxyAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        if (string.IsNullOrWhiteSpace(ProxyAddress))
        {
            _main.SetStatus("请输入代理地址，例如 192.168.1.10:8888");
            return;
        }

        await _main.RunBusyAsync("正在设置 HTTP 代理...", async ct =>
        {
            var (_, msg) = await _main.AdbService.SetHttpProxyAsync(dev.Serial, ProxyAddress, ct);
            _main.SetStatus(msg);
        });
    }

    [RelayCommand]
    public async Task ClearProxyAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        await _main.RunBusyAsync("正在清除 HTTP 代理...", async ct =>
        {
            var (_, msg) = await _main.AdbService.ClearHttpProxyAsync(dev.Serial, ct);
            _main.SetStatus(msg);
        });
    }

    [RelayCommand]
    public void FillLocalProxyIp()
    {
        var port = "8888";
        var idx = ProxyAddress.LastIndexOf(':');
        if (idx > 0 && idx + 1 < ProxyAddress.Length) port = ProxyAddress[(idx + 1)..];
        ProxyAddress = $"{AdbService.GetLocalLanIp()}:{port}";
    }

    [RelayCommand]
    public async Task ToggleLayoutBoundsAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        await _main.AdbService.SetLayoutBoundsAsync(dev.Serial, LayoutBoundsEnabled);
        _main.SetStatus($"布局边界已{(LayoutBoundsEnabled ? "开启" : "关闭")}");
    }

    [RelayCommand]
    public async Task ToggleShowTouchesAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        await _main.AdbService.SetShowTouchesAsync(dev.Serial, ShowTouchesEnabled);
        _main.SetStatus($"显示点击位置已{(ShowTouchesEnabled ? "开启" : "关闭")}");
    }

    [RelayCommand]
    public async Task TogglePointerLocationAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        await _main.AdbService.SetPointerLocationAsync(dev.Serial, PointerLocationEnabled);
        _main.SetStatus($"指针位置已{(PointerLocationEnabled ? "开启" : "关闭")}");
    }

    [RelayCommand]
    public async Task ToggleStayAwakeAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        await _main.AdbService.SetStayAwakeAsync(dev.Serial, StayAwakeEnabled);
        _main.SetStatus($"充电保持亮屏已{(StayAwakeEnabled ? "开启" : "关闭")}");
    }
}
