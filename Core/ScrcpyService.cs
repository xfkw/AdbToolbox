using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using AdbToolbox.Models;

namespace AdbToolbox.Core;

public enum ScrcpyPreset
{
    Regular,
    Fullscreen,
    ScreenOff,
    TvCompatible,
    HighQuality
}

public class ScrcpyLaunchOptions
{
    public int MaxSize { get; set; } // 0 = native
    public int BitRateMbps { get; set; } = 4;
    public int MaxFps { get; set; } = 60;
    public bool Fullscreen { get; set; }
    public bool AlwaysOnTop { get; set; }
    public bool TurnScreenOff { get; set; }
    public bool StayAwake { get; set; } = true;
    public bool EnableAudio { get; set; } = true;
    public string MouseMode { get; set; } = "sdk";
    public string KeyboardMode { get; set; } = "sdk";
    public string? RecordPath { get; set; }
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public int? WindowWidth { get; set; }
    public string? WindowTitle { get; set; }
}

public class ScrcpyService
{
    private const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private readonly ConfigService _configService;
    private readonly List<MirrorSession> _activeSessions = new();
    private readonly object _lock = new();

    public event Action<MirrorSession>? SessionStarted;
    public event Action<MirrorSession>? SessionExited;

    public ScrcpyService(ConfigService configService)
    {
        _configService = configService;
    }

    public string? ScrcpyPath => ToolLocator.FindScrcpy(_configService.Config.ScrcpyPath);

    public bool IsAvailable => !string.IsNullOrEmpty(ScrcpyPath) && File.Exists(ScrcpyPath);

    public async Task<string> GetVersionAsync()
    {
        if (!IsAvailable) return "未检测到 scrcpy.exe";
        var res = await ProcessRunner.RunAsync(ScrcpyPath!, "--version", 5000);
        if (!res.Success) return "已找到 scrcpy.exe";
        var first = res.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return first ?? "scrcpy 就绪";
    }

    public (bool Success, string Message) Launch(string serial, ScrcpyPreset preset, string? windowTitle = null)
    {
        var opts = preset switch
        {
            ScrcpyPreset.Fullscreen => new ScrcpyLaunchOptions { Fullscreen = true, MaxSize = 0, BitRateMbps = 8, MaxFps = 60, WindowTitle = windowTitle },
            ScrcpyPreset.ScreenOff => new ScrcpyLaunchOptions { TurnScreenOff = true, StayAwake = true, MaxSize = 1080, BitRateMbps = 4, MaxFps = 60, WindowTitle = windowTitle },
            ScrcpyPreset.TvCompatible => new ScrcpyLaunchOptions { MaxSize = 720, BitRateMbps = 2, MaxFps = 30, WindowTitle = windowTitle },
            ScrcpyPreset.HighQuality => new ScrcpyLaunchOptions { MaxSize = 1920, BitRateMbps = 8, MaxFps = 60, WindowTitle = windowTitle },
            _ => new ScrcpyLaunchOptions { MaxSize = 1280, BitRateMbps = 4, MaxFps = 60, WindowTitle = windowTitle }
        };

        var fakeDev = new AdbDevice { Serial = serial, Model = windowTitle ?? serial, State = "device" };
        var (ok, _, msg) = LaunchSession(fakeDev, opts);
        return (ok, msg);
    }

    public (bool Success, MirrorSession? Session, string Message) LaunchSession(AdbDevice device, ScrcpyLaunchOptions options)
    {
        var exe = ScrcpyPath;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            return (false, null, "未找到 scrcpy.exe，请在“设置”中指定路径，或将其放到 tools\\scrcpy\\ 文件夹下。");

        var args = new List<string> { $"-s \"{device.Serial}\"" };
        var title = string.IsNullOrWhiteSpace(options.WindowTitle) ? device.DisplayName : options.WindowTitle;
        args.Add($"--window-title \"{title}\"");

        if (options.MaxSize > 0)
            args.Add($"--max-size {options.MaxSize}");
        if (options.BitRateMbps > 0)
            args.Add($"--video-bit-rate {options.BitRateMbps}M");
        if (options.MaxFps > 0)
            args.Add($"--max-fps {options.MaxFps}");
        if (options.Fullscreen)
            args.Add("--fullscreen");
        if (options.AlwaysOnTop)
            args.Add("--always-on-top");
        if (options.TurnScreenOff)
            args.Add("--turn-screen-off");
        if (options.StayAwake)
            args.Add("--stay-awake");
        if (!options.EnableAudio)
            args.Add("--no-audio");
        if (!string.IsNullOrWhiteSpace(options.MouseMode) && options.MouseMode != "sdk")
            args.Add($"--mouse={options.MouseMode}");
        if (!string.IsNullOrWhiteSpace(options.KeyboardMode) && options.KeyboardMode != "sdk")
            args.Add($"--keyboard={options.KeyboardMode}");
        if (!string.IsNullOrWhiteSpace(options.RecordPath))
            args.Add($"--record=\"{options.RecordPath}\"");
        if (options.WindowX.HasValue)
            args.Add($"--window-x {options.WindowX.Value}");
        if (options.WindowY.HasValue)
            args.Add($"--window-y {options.WindowY.Value}");
        if (options.WindowWidth.HasValue)
            args.Add($"--window-width {options.WindowWidth.Value}");

        try
        {
            var process = ProcessRunner.StartDetached(exe, string.Join(' ', args));
            var resText = options.MaxSize == 0 ? "原始" : $"{options.MaxSize}p";
            var session = new MirrorSession
            {
                DeviceSerial = device.Serial,
                DeviceName = string.IsNullOrWhiteSpace(device.DisplayName) ? device.Serial : device.DisplayName,
                ProcessId = process.Id,
                Summary = $"{resText} · {options.BitRateMbps}M · {options.MaxFps}fps",
                ModeText = options.Fullscreen ? "全屏" : "窗口",
                IsRecording = !string.IsNullOrWhiteSpace(options.RecordPath),
                RecordPath = options.RecordPath,
                Process = process
            };

            lock (_lock)
            {
                _activeSessions.Add(session);
            }

            process.Exited += (_, _) =>
            {
                lock (_lock)
                {
                    _activeSessions.Remove(session);
                }
                SessionExited?.Invoke(session);
            };

            SessionStarted?.Invoke(session);
            return (true, session, session.IsRecording
                ? $"已启动投屏并录制：{Path.GetFileName(options.RecordPath)}"
                : $"已启动投屏：{session.DeviceName}");
        }
        catch (Exception ex)
        {
            return (false, null, $"启动 scrcpy 失败：{ex.Message}");
        }
    }

    public bool FocusSession(MirrorSession session)
    {
        try
        {
            var p = session.Process;
            if (p == null || p.HasExited) return false;
            p.Refresh();
            var hwnd = p.MainWindowHandle;
            if (hwnd == IntPtr.Zero) return false;
            ShowWindow(hwnd, SW_RESTORE);
            return SetForegroundWindow(hwnd);
        }
        catch
        {
            return false;
        }
    }

    public void StopSession(MirrorSession session)
    {
        if (session.Process != null)
            ProcessRunner.TryKillTree(session.Process);
    }

    public void StopAllSessions()
    {
        List<MirrorSession> snapshot;
        lock (_lock)
        {
            snapshot = _activeSessions.ToList();
        }
        foreach (var s in snapshot)
            StopSession(s);
    }
}
