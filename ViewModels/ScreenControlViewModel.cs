using System.Collections.ObjectModel;
using System.Windows;
using AdbToolbox.Core;
using AdbToolbox.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace AdbToolbox.ViewModels;

public record OptionItem<T>(string Label, T Value);

public partial class ScreenControlViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public ObservableCollection<MirrorSession> ActiveSessions { get; } = new();

    public List<OptionItem<int>> ResolutionOptions { get; } = new()
    {
        new("原始分辨率", 0),
        new("720p (兼容老盒子)", 720),
        new("1080p (推荐)", 1080),
        new("1280p", 1280),
        new("1920p (超清)", 1920)
    };

    public List<OptionItem<int>> BitRateOptions { get; } = new()
    {
        new("1 Mbps (极低延迟)", 1),
        new("2 Mbps (老盒子/弱网)", 2),
        new("4 Mbps (均衡推荐)", 4),
        new("8 Mbps (高画质)", 8),
        new("12 Mbps (超清)", 12),
        new("16 Mbps (局域网极清)", 16)
    };

    public List<OptionItem<int>> FpsOptions { get; } = new()
    {
        new("15 fps", 15),
        new("30 fps", 30),
        new("60 fps (推荐)", 60),
        new("90 fps", 90),
        new("120 fps", 120)
    };

    public List<OptionItem<string>> InputModeOptions { get; } = new()
    {
        new("SDK（兼容性最好）", "sdk"),
        new("UHID（原生键鼠/支持中文）", "uhid")
    };

    [ObservableProperty]
    private int _selectedMaxSize = 1080;

    [ObservableProperty]
    private int _selectedBitRate = 4;

    [ObservableProperty]
    private int _selectedFps = 60;

    [ObservableProperty]
    private string _selectedMouseMode = "sdk";

    [ObservableProperty]
    private string _selectedKeyboardMode = "sdk";

    [ObservableProperty]
    private bool _fullscreen;

    [ObservableProperty]
    private bool _alwaysOnTop;

    [ObservableProperty]
    private bool _turnScreenOff;

    [ObservableProperty]
    private bool _stayAwake = true;

    [ObservableProperty]
    private bool _enableAudio = true;

    [ObservableProperty]
    private string _scrcpyStatusText = "检测中...";

    [ObservableProperty]
    private bool _isScrcpyAvailable;

    public bool HasActiveSessions => ActiveSessions.Count > 0;
    public QuickWorkbenchViewModel QuickVm => _main.QuickVm;

    public ScreenControlViewModel(MainViewModel main)
    {
        _main = main;
        _main.ScrcpyService.SessionStarted += OnSessionStarted;
        _main.ScrcpyService.SessionExited += OnSessionExited;
        ActiveSessions.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasActiveSessions));
    }

    public async Task RefreshScrcpyStatusAsync()
    {
        IsScrcpyAvailable = _main.ScrcpyService.IsAvailable;
        ScrcpyStatusText = await _main.ScrcpyService.GetVersionAsync();
    }

    private void OnSessionStarted(MirrorSession session)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!ActiveSessions.Any(s => s.SessionId == session.SessionId))
                ActiveSessions.Add(session);
        });
    }

    private void OnSessionExited(MirrorSession session)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            var existing = ActiveSessions.FirstOrDefault(s => s.SessionId == session.SessionId);
            if (existing != null) ActiveSessions.Remove(existing);
        });
    }

    private ScrcpyLaunchOptions BuildCurrentOptions(string? recordPath = null) => new()
    {
        MaxSize = SelectedMaxSize,
        BitRateMbps = SelectedBitRate,
        MaxFps = SelectedFps,
        Fullscreen = Fullscreen,
        AlwaysOnTop = AlwaysOnTop,
        TurnScreenOff = TurnScreenOff,
        StayAwake = StayAwake,
        EnableAudio = EnableAudio,
        MouseMode = SelectedMouseMode,
        KeyboardMode = SelectedKeyboardMode,
        RecordPath = recordPath
    };

    [RelayCommand]
    public void LaunchCurrent()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        var (_, _, msg) = _main.ScrcpyService.LaunchSession(dev, BuildCurrentOptions());
        _main.SetStatus(msg);
    }

    [RelayCommand]
    public void LaunchPreset(string presetName)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        var preset = presetName switch
        {
            "Fullscreen" => ScrcpyPreset.Fullscreen,
            "ScreenOff" => ScrcpyPreset.ScreenOff,
            "TvCompatible" => ScrcpyPreset.TvCompatible,
            "HighQuality" => ScrcpyPreset.HighQuality,
            _ => ScrcpyPreset.Regular
        };
        var (_, msg) = _main.ScrcpyService.Launch(dev.Serial, preset, dev.DisplayName);
        _main.SetStatus(msg);
    }

    [RelayCommand]
    public void LaunchAndRecord()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        var dialog = new SaveFileDialog
        {
            Title = "保存投屏录像",
            Filter = "MP4 视频 (*.mp4)|*.mp4",
            FileName = $"scrcpy_{DateTime.Now:yyyyMMdd_HHmmss}.mp4"
        };
        if (dialog.ShowDialog() != true) return;

        var (_, _, msg) = _main.ScrcpyService.LaunchSession(dev, BuildCurrentOptions(dialog.FileName));
        _main.SetStatus(msg);
    }

    [RelayCommand]
    public void LaunchAllOnline()
    {
        var online = _main.Devices.Where(d => d.IsOnline).ToList();
        if (online.Count == 0)
        {
            _main.SetStatus("当前没有已连接的在线设备");
            return;
        }

        int started = 0;
        const int tileWidth = 420;
        const int gap = 20;
        for (int i = 0; i < online.Count; i++)
        {
            var opts = BuildCurrentOptions();
            opts.Fullscreen = false;
            opts.WindowWidth = tileWidth;
            opts.WindowX = 40 + (i % 3) * (tileWidth + gap);
            opts.WindowY = 60 + (i / 3) * 40;
            var (ok, _, _) = _main.ScrcpyService.LaunchSession(online[i], opts);
            if (ok) started++;
        }

        _main.SetStatus($"已启动 {started}/{online.Count} 台设备的投屏窗口（自动平铺排列）");
    }

    [RelayCommand]
    public void FocusSession(MirrorSession? session)
    {
        if (session == null) return;
        var ok = _main.ScrcpyService.FocusSession(session);
        if (!ok) _main.SetStatus("未能前置该窗口（可能已关闭）");
    }

    [RelayCommand]
    public void StopSession(MirrorSession? session)
    {
        if (session == null) return;
        _main.ScrcpyService.StopSession(session);
        _main.SetStatus($"已关闭投屏：{session.DeviceName}");
    }

    [RelayCommand]
    public void StopAllSessions()
    {
        _main.ScrcpyService.StopAllSessions();
        _main.SetStatus("已关闭全部投屏窗口");
    }
}
