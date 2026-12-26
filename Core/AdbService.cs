using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using AdbToolbox.Models;

namespace AdbToolbox.Core;

public record CpuSample(long Total, long Idle);

public class TelemetrySnapshot
{
    public double CpuPercent { get; init; }
    public bool HasCpuDelta { get; init; }
    public CpuSample? NextCpuSample { get; init; }
    public double MemoryPercent { get; init; }
    public string MemoryText { get; init; } = "—";
    public double StoragePercent { get; init; }
    public string StorageText { get; init; } = "—";
    public bool HasBattery { get; init; }
    public int BatteryLevel { get; init; } = -1;
    public double TemperatureC { get; init; }
    public bool IsCharging { get; init; }
    public string UptimeText { get; init; } = "—";
}

public class AdbService
{
    private readonly ConfigService _configService;
    private Process? _recordingProcess;
    private string? _recordingRemotePath;

    public AdbService(ConfigService configService)
    {
        _configService = configService;
    }

    public string? AdbPath => ToolLocator.FindAdb(_configService.Config.AdbPath);

    public bool IsAdbAvailable => !string.IsNullOrEmpty(AdbPath) && File.Exists(AdbPath);

    private string RequireAdb()
    {
        var path = AdbPath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            throw new FileNotFoundException("未找到 adb.exe，请在“设置”页面指定路径或将其放入 tools 目录。");
        return path;
    }

    public Task<ProcessResult> RunRawAsync(string args, int timeoutMs = 15000, CancellationToken ct = default)
        => ProcessRunner.RunAsync(RequireAdb(), args, timeoutMs, ct);

    public Task<ProcessResult> RunDeviceAsync(string serial, string args, int timeoutMs = 15000, CancellationToken ct = default)
        => ProcessRunner.RunAsync(RequireAdb(), $"-s \"{serial}\" {args}", timeoutMs, ct);

    public Task<ProcessResult> RunShellAsync(string serial, string shellCmd, int timeoutMs = 15000, CancellationToken ct = default)
        => RunDeviceAsync(serial, $"shell \"{EscapeForDoubleQuotes(shellCmd)}\"", timeoutMs, ct);

    public async Task<string> GetVersionAsync()
    {
        if (!IsAdbAvailable) return "未检测到 adb.exe";
        var res = await RunRawAsync("version", 5000);
        if (!res.Success) return "获取版本失败";
        var first = res.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return first ?? "未知版本";
    }

    public async Task<List<AdbDevice>> GetDevicesAsync(CancellationToken ct = default)
    {
        var res = await RunRawAsync("devices -l", 10000, ct);
        if (!res.Success)
            throw new InvalidOperationException(TranslateError(res.CombinedOutput));

        var list = new List<AdbDevice>();
        var lines = res.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("*")) continue;

            var parts = Regex.Split(line, @"\s+");
            if (parts.Length < 2) continue;

            var serial = parts[0];
            var state = parts[1];
            string model = string.Empty, product = string.Empty;

            for (int i = 2; i < parts.Length; i++)
            {
                if (parts[i].StartsWith("model:", StringComparison.OrdinalIgnoreCase))
                    model = parts[i][6..].Replace('_', ' ');
                else if (parts[i].StartsWith("product:", StringComparison.OrdinalIgnoreCase))
                    product = parts[i][8..];
            }

            var saved = _configService.Config.SavedDevices.FirstOrDefault(
                d => string.Equals(d.Address, serial, StringComparison.OrdinalIgnoreCase));

            list.Add(new AdbDevice
            {
                Serial = serial,
                State = state,
                Model = model,
                Product = product,
                Alias = saved?.Name ?? string.Empty
            });
        }

        return list;
    }

    public async Task PopulateDeviceDetailsAsync(AdbDevice device, CancellationToken ct = default)
    {
        if (!device.IsOnline) return;

        var propsTask = RunShellAsync(device.Serial,
            "getprop ro.product.model; echo ---; getprop ro.build.version.release; echo ---; getprop ro.build.version.sdk; echo ---; getprop ro.build.characteristics",
            8000, ct);
        var batteryTask = RunShellAsync(device.Serial, "dumpsys battery", 8000, ct);
        var sizeTask = RunShellAsync(device.Serial, "wm size; echo ---; wm density", 6000, ct);
        var ipTask = RunShellAsync(device.Serial, "ip -f inet addr show wlan0; ip -f inet addr show eth0", 6000, ct);
        var rootTask = RunShellAsync(device.Serial, "id; which su", 5000, ct);
        var featuresTask = RunShellAsync(device.Serial, "pm list features", 8000, ct);

        await Task.WhenAll(propsTask, batteryTask, sizeTask, ipTask, rootTask, featuresTask);

        string characteristics = string.Empty;
        if (propsTask.Result.Success)
        {
            var segments = propsTask.Result.StdOut.Split(new[] { "---" }, StringSplitOptions.None)
                .Select(s => s.Trim()).ToArray();
            if (segments.Length > 0 && !string.IsNullOrWhiteSpace(segments[0]))
                device.Model = segments[0];
            if (segments.Length > 1 && !string.IsNullOrWhiteSpace(segments[1]))
                device.AndroidVersion = segments[1];
            if (segments.Length > 2 && int.TryParse(segments[2], out var sdk))
                device.SdkInt = sdk;
            if (segments.Length > 3)
                characteristics = segments[3].ToLowerInvariant();
        }

        if (batteryTask.Result.Success)
        {
            var m = Regex.Match(batteryTask.Result.StdOut, @"level:\s*(\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out var lvl))
                device.BatteryLevel = lvl;
        }

        if (sizeTask.Result.Success)
        {
            var sizeParts = sizeTask.Result.StdOut.Split(new[] { "---" }, StringSplitOptions.None);
            var sizeText = sizeParts.Length > 0 ? sizeParts[0] : string.Empty;
            var overrideMatch = Regex.Match(sizeText, @"Override size:\s*(\d+x\d+)");
            var physicalMatch = Regex.Match(sizeText, @"Physical size:\s*(\d+x\d+)");
            device.Resolution = overrideMatch.Success
                ? overrideMatch.Groups[1].Value
                : physicalMatch.Success
                    ? physicalMatch.Groups[1].Value
                    : string.Empty;

            if (sizeParts.Length > 1)
            {
                var ovDpi = Regex.Match(sizeParts[1], @"Override density:\s*(\d+)");
                var phDpi = Regex.Match(sizeParts[1], @"Physical density:\s*(\d+)");
                var dpiStr = ovDpi.Success ? ovDpi.Groups[1].Value : phDpi.Success ? phDpi.Groups[1].Value : string.Empty;
                if (int.TryParse(dpiStr, out var dpiVal))
                    device.Dpi = dpiVal;
            }
        }

        // Auto-classify device category (Phone / Tablet / TV·Box / Car / Watch)
        var features = featuresTask.Result.Success ? featuresTask.Result.StdOut.ToLowerInvariant() : string.Empty;
        var hasPresentFalse = batteryTask.Result.Success &&
            Regex.IsMatch(batteryTask.Result.StdOut, @"present:\s*false", RegexOptions.IgnoreCase);

        if (features.Contains("android.hardware.type.watch") || characteristics.Contains("watch"))
        {
            device.DeviceCategory = "手表";
            device.CategoryIcon = "⌚";
        }
        else if (features.Contains("android.hardware.type.automotive") || characteristics.Contains("automotive"))
        {
            device.DeviceCategory = "车机";
            device.CategoryIcon = "🚗";
        }
        else if (features.Contains("android.software.leanback") || features.Contains("android.hardware.type.television")
                 || characteristics.Contains("tv") || characteristics.Contains("box") || hasPresentFalse)
        {
            device.DeviceCategory = "TV/盒子";
            device.CategoryIcon = "📺";
        }
        else if (characteristics.Contains("tablet"))
        {
            device.DeviceCategory = "平板";
            device.CategoryIcon = "📟";
        }
        else
        {
            device.DeviceCategory = "手机";
            device.CategoryIcon = "📱";
        }

        if (ipTask.Result.Success)
        {
            var ipMatch = Regex.Match(ipTask.Result.StdOut, @"inet\s+(\d+\.\d+\.\d+\.\d+)/");
            if (ipMatch.Success)
                device.IpAddress = ipMatch.Groups[1].Value;
        }

        if (string.IsNullOrEmpty(device.IpAddress) && device.IsWireless)
        {
            var colonIdx = device.Serial.IndexOf(':');
            if (colonIdx > 0) device.IpAddress = device.Serial[..colonIdx];
        }

        if (rootTask.Result.Success)
        {
            var outText = rootTask.Result.StdOut;
            device.IsRooted = outText.Contains("uid=0(") || outText.Contains("/su");
        }
    }

    public async Task<TelemetrySnapshot?> GetTelemetryAsync(
        string serial,
        CpuSample? previousCpu,
        CancellationToken ct = default)
    {
        const string cmd = "echo ===STAT===; head -n 1 /proc/stat; echo ===MEM===; head -n 6 /proc/meminfo; echo ===DF===; df -k /data; echo ===BAT===; dumpsys battery; echo ===UP===; cat /proc/uptime";
        var res = await RunShellAsync(serial, cmd, 4000, ct);
        if (!res.Success && string.IsNullOrWhiteSpace(res.StdOut))
            return null;

        var raw = res.StdOut;
        var statSec = ExtractSection(raw, "===STAT===", "===MEM===");
        var memSec = ExtractSection(raw, "===MEM===", "===DF===");
        var dfSec = ExtractSection(raw, "===DF===", "===BAT===");
        var batSec = ExtractSection(raw, "===BAT===", "===UP===");
        var upSec = ExtractSection(raw, "===UP===", null);

        // CPU
        CpuSample? nextSample = null;
        double cpuPct = 0;
        bool hasCpuDelta = false;
        var cpuLine = statSec.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(l => l.TrimStart().StartsWith("cpu "));
        if (cpuLine != null)
        {
            var nums = Regex.Split(cpuLine.Trim(), @"\s+").Skip(1)
                .Select(s => long.TryParse(s, out var v) ? v : (long?)null)
                .Where(v => v.HasValue)
                .Select(v => v!.Value)
                .ToArray();
            if (nums.Length >= 4)
            {
                long total = nums.Sum();
                long idle = nums[3] + (nums.Length > 4 ? nums[4] : 0);
                nextSample = new CpuSample(total, idle);
                if (previousCpu != null)
                {
                    var totalDelta = total - previousCpu.Total;
                    var idleDelta = idle - previousCpu.Idle;
                    if (totalDelta > 0)
                    {
                        cpuPct = Math.Clamp((totalDelta - idleDelta) * 100.0 / totalDelta, 0, 100);
                        hasCpuDelta = true;
                    }
                }
            }
        }

        // Memory
        double memPct = 0;
        string memText = "—";
        long memTotal = ParseMemKb(memSec, "MemTotal:");
        long memAvail = ParseMemKb(memSec, "MemAvailable:");
        if (memAvail <= 0)
        {
            // Android 4.4 / 5.0 fallback
            var memFree = ParseMemKb(memSec, "MemFree:");
            var buffers = ParseMemKb(memSec, "Buffers:");
            var cached = ParseMemKb(memSec, "Cached:");
            memAvail = memFree + buffers + cached;
        }
        if (memTotal > 0)
        {
            var used = Math.Max(0, memTotal - memAvail);
            memPct = Math.Clamp(used * 100.0 / memTotal, 0, 100);
            memText = $"{used / 1048576.0:F1} / {memTotal / 1048576.0:F1} GB";
        }

        // Storage (/data)
        double storagePct = 0;
        string storageText = "—";
        foreach (var rawLine in dfSec.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("Filesystem", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = Regex.Split(line, @"\s+");
            if (parts.Length >= 4 && long.TryParse(parts[1], out var totalKb) && long.TryParse(parts[2], out var usedKb) && totalKb > 0)
            {
                storagePct = Math.Clamp(usedKb * 100.0 / totalKb, 0, 100);
                storageText = $"{usedKb / 1048576.0:F1} / {totalKb / 1048576.0:F1} GB";
                break;
            }
        }

        // Battery / Temperature (handles AC-only TV boxes gracefully)
        bool present = true;
        var presentMatch = Regex.Match(batSec, @"present:\s*(true|false)", RegexOptions.IgnoreCase);
        if (presentMatch.Success)
            present = string.Equals(presentMatch.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);

        int batLevel = -1;
        var lvlMatch = Regex.Match(batSec, @"level:\s*(\d+)");
        if (lvlMatch.Success && int.TryParse(lvlMatch.Groups[1].Value, out var lvl))
            batLevel = Math.Clamp(lvl, 0, 100);

        double tempC = 0;
        var tempMatch = Regex.Match(batSec, @"temperature:\s*(\d+)");
        if (tempMatch.Success && int.TryParse(tempMatch.Groups[1].Value, out var rawTemp))
            tempC = rawTemp / 10.0;

        bool isCharging = false;
        var statusMatch = Regex.Match(batSec, @"status:\s*(\d+)");
        if (statusMatch.Success && int.TryParse(statusMatch.Groups[1].Value, out var statusCode))
            isCharging = statusCode is 2 or 5;

        bool hasBattery = present && batLevel >= 0;

        // Uptime
        string uptimeText = "—";
        var upMatch = Regex.Match(upSec.Trim(), @"^(\d+(?:\.\d+)?)");
        if (upMatch.Success && double.TryParse(upMatch.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var upSecVal))
        {
            var ts = TimeSpan.FromSeconds(upSecVal);
            if (ts.Days > 0)
                uptimeText = $"{ts.Days}天 {ts.Hours}小时 {ts.Minutes}分";
            else if (ts.Hours > 0)
                uptimeText = $"{ts.Hours}小时 {ts.Minutes}分";
            else
                uptimeText = $"{ts.Minutes}分 {ts.Seconds}秒";
        }

        return new TelemetrySnapshot
        {
            CpuPercent = cpuPct,
            HasCpuDelta = hasCpuDelta,
            NextCpuSample = nextSample,
            MemoryPercent = memPct,
            MemoryText = memText,
            StoragePercent = storagePct,
            StorageText = storageText,
            HasBattery = hasBattery,
            BatteryLevel = batLevel,
            TemperatureC = tempC,
            IsCharging = isCharging,
            UptimeText = uptimeText
        };
    }

    private static string ExtractSection(string text, string startMarker, string? endMarker)
    {
        var s = text.IndexOf(startMarker, StringComparison.Ordinal);
        if (s < 0) return string.Empty;
        s += startMarker.Length;
        if (endMarker == null) return text[s..];
        var e = text.IndexOf(endMarker, s, StringComparison.Ordinal);
        return e < 0 ? text[s..] : text[s..e];
    }

    private static long ParseMemKb(string memSec, string key)
    {
        var m = Regex.Match(memSec, $@"{Regex.Escape(key)}\s+(\d+)");
        return m.Success && long.TryParse(m.Groups[1].Value, out var v) ? v : 0;
    }

    public async Task<(bool Success, string Message)> ConnectWirelessAsync(string ipPort, CancellationToken ct = default)
    {
        ipPort = ipPort.Trim();
        if (string.IsNullOrEmpty(ipPort)) return (false, "请输入 IP 地址");
        if (!ipPort.Contains(':')) ipPort += ":5555";

        var res = await RunRawAsync($"connect \"{ipPort}\"", 10000, ct);
        var output = res.CombinedOutput;
        var ok = res.Success && (output.Contains("connected to", StringComparison.OrdinalIgnoreCase)
            || output.Contains("already connected", StringComparison.OrdinalIgnoreCase));
        if (ok)
            _configService.UpsertSavedDevice(ipPort);
        return (ok, ok ? $"已连接 {ipPort}" : TranslateError(output));
    }

    public async Task<(bool Success, string Message)> DisconnectAsync(string serial, CancellationToken ct = default)
    {
        var res = await RunRawAsync($"disconnect \"{serial}\"", 8000, ct);
        return (res.Success, res.CombinedOutput);
    }

    public async Task<(bool Success, string Message)> PairWirelessAsync(string ipPort, string pairCode, CancellationToken ct = default)
    {
        var res = await RunRawAsync($"pair \"{ipPort.Trim()}\" \"{pairCode.Trim()}\"", 15000, ct);
        var ok = res.Success && res.CombinedOutput.Contains("Successfully paired", StringComparison.OrdinalIgnoreCase);
        return (ok, ok ? $"配对成功：{ipPort}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> EnableTcpipAsync(string serial, int port = 5555, CancellationToken ct = default)
    {
        var res = await RunDeviceAsync(serial, $"tcpip {port}", 10000, ct);
        return (res.Success, res.Success ? $"已开启无线调试端口 {port}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> RestartServerAsync(CancellationToken ct = default)
    {
        await RunRawAsync("kill-server", 8000, ct);
        var start = await RunRawAsync("start-server", 10000, ct);
        return (start.Success, start.Success ? "ADB 服务已重启" : TranslateError(start.CombinedOutput));
    }

    public async Task<List<(int Pid, string ProcessName)>> FindPort5037OccupiersAsync()
    {
        var result = new List<(int Pid, string ProcessName)>();
        var res = await ProcessRunner.RunAsync("netstat", "-ano", 8000);
        if (!res.Success) return result;

        var pids = new HashSet<int>();
        foreach (var line in res.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.Contains(":5037 ") || !line.Contains("LISTENING", StringComparison.OrdinalIgnoreCase))
                continue;
            var parts = Regex.Split(line.Trim(), @"\s+");
            if (parts.Length >= 5 && int.TryParse(parts[^1], out var pid) && pid > 0)
                pids.Add(pid);
        }

        foreach (var pid in pids)
        {
            try
            {
                var p = Process.GetProcessById(pid);
                result.Add((pid, p.ProcessName));
            }
            catch
            {
                result.Add((pid, "已退出或无权限访问"));
            }
        }

        return result;
    }

    public bool KillProcessById(int pid, out string error)
    {
        try
        {
            var p = Process.GetProcessById(pid);
            p.Kill(entireProcessTree: true);
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public Task<ProcessResult> SendKeyEventAsync(string serial, int keyCode, CancellationToken ct = default)
        => RunShellAsync(serial, $"input keyevent {keyCode}", 5000, ct);

    public async Task<(bool Success, string Message)> SendTextAsync(string serial, string text, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(text)) return (false, "请输入文本");
        var hasNonAscii = text.Any(c => c > 127);
        if (hasNonAscii)
        {
            return (false, "标准 adb input text 不支持中文/非ASCII字符，请使用 scrcpy 投屏后直接粘贴中文。");
        }

        // adb shell input text expects %s for spaces and shell-escaped specials
        var escaped = text
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("'", "\\'")
            .Replace(" ", "%s")
            .Replace("&", "\\&")
            .Replace("|", "\\|")
            .Replace(";", "\\;")
            .Replace("<", "\\<")
            .Replace(">", "\\>")
            .Replace("(", "\\(")
            .Replace(")", "\\)")
            .Replace("$", "\\$");

        var res = await RunDeviceAsync(serial, $"shell input text \"{escaped}\"", 8000, ct);
        return (res.Success, res.Success ? "文本已发送到设备焦点" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, byte[] PngBytes, string Error)> CaptureScreenshotAsync(string serial, CancellationToken ct = default)
    {
        var adb = RequireAdb();
        // Fast path: exec-out screencap -p (Android 5.0+)
        var (ok, bytes, err) = await ProcessRunner.RunBinaryAsync(adb, $"-s \"{serial}\" exec-out screencap -p", 15000, ct);
        if (ok && IsValidPng(bytes))
            return (true, bytes, string.Empty);

        // Fallback for older Android 4.4 / some TV boxes
        var remoteTmp = "/data/local/tmp/_adbtoolbox_sc.png";
        var localTmp = Path.Combine(Path.GetTempPath(), $"adbtoolbox_sc_{Guid.NewGuid():N}.png");
        try
        {
            var cap = await RunShellAsync(serial, $"screencap -p {remoteTmp}", 15000, ct);
            if (!cap.Success) return (false, Array.Empty<byte>(), TranslateError(cap.CombinedOutput));

            var pull = await RunDeviceAsync(serial, $"pull {remoteTmp} \"{localTmp}\"", 15000, ct);
            if (!pull.Success || !File.Exists(localTmp))
                return (false, Array.Empty<byte>(), TranslateError(pull.CombinedOutput));

            var fileBytes = await File.ReadAllBytesAsync(localTmp, ct);
            if (!IsValidPng(fileBytes))
                return (false, Array.Empty<byte>(), "截屏数据无效（部分盒子受 DRM 保护无法截屏）");

            return (true, fileBytes, string.Empty);
        }
        finally
        {
            _ = RunShellAsync(serial, $"rm -f {remoteTmp}", 3000);
            try { if (File.Exists(localTmp)) File.Delete(localTmp); } catch { }
        }
    }

    public bool IsRecording => _recordingProcess is { HasExited: false };

    public void StartScreenRecord(string serial)
    {
        if (IsRecording) return;
        var adb = RequireAdb();
        _recordingRemotePath = $"/sdcard/_adbtoolbox_rec_{DateTime.Now:yyyyMMdd_HHmmss}.mp4";
        _recordingProcess = ProcessRunner.StartDetached(adb, $"-s \"{serial}\" shell screenrecord \"{_recordingRemotePath}\"");
    }

    public async Task<(bool Success, string Message)> StopScreenRecordAndPullAsync(string serial, string localSavePath, CancellationToken ct = default)
    {
        if (_recordingProcess != null)
        {
            ProcessRunner.TryKillTree(_recordingProcess);
            _recordingProcess = null;
        }

        // Wait briefly for mp4 trailer to flush on device
        await Task.Delay(1200, ct);
        if (string.IsNullOrEmpty(_recordingRemotePath))
            return (false, "没有进行中的录屏");

        var remote = _recordingRemotePath;
        _recordingRemotePath = null;

        var pull = await RunDeviceAsync(serial, $"pull \"{remote}\" \"{localSavePath}\"", 60000, ct);
        _ = RunShellAsync(serial, $"rm -f \"{remote}\"", 5000);
        return (pull.Success, pull.Success ? $"录屏已保存到：{localSavePath}" : TranslateError(pull.CombinedOutput));
    }

    public async Task<(string Package, string Activity, string Raw)> GetForegroundAppAsync(string serial, CancellationToken ct = default)
    {
        var res = await RunShellAsync(serial, "dumpsys window windows | grep -E 'mCurrentFocus|mFocusedApp'", 8000, ct);
        var text = res.StdOut;
        var parsed = ParseComponent(text);
        if (!string.IsNullOrEmpty(parsed.Package))
            return (parsed.Package, parsed.Activity, text.Trim());

        var res2 = await RunShellAsync(serial, "dumpsys activity activities | grep -E 'mResumedActivity|topResumedActivity|ResumedActivity'", 8000, ct);
        var parsed2 = ParseComponent(res2.StdOut);
        if (!string.IsNullOrEmpty(parsed2.Package))
            return (parsed2.Package, parsed2.Activity, res2.StdOut.Trim());

        // Fallback without grep (some stripped ROMs)
        var res3 = await RunShellAsync(serial, "dumpsys window", 10000, ct);
        var parsed3 = ParseComponent(res3.StdOut);
        return (parsed3.Package, parsed3.Activity, parsed3.Raw);
    }

    public Task<ProcessResult> RebootAsync(string serial, string mode = "", CancellationToken ct = default)
    {
        var args = string.IsNullOrWhiteSpace(mode) ? "reboot" : $"reboot {mode}";
        return RunDeviceAsync(serial, args, 10000, ct);
    }

    public async Task<(bool Success, string Message)> SetHttpProxyAsync(string serial, string hostPort, CancellationToken ct = default)
    {
        var res = await RunShellAsync(serial, $"settings put global http_proxy \"{hostPort.Trim()}\"", 8000, ct);
        return (res.Success, res.Success ? $"全局 HTTP 代理已设为 {hostPort}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> ClearHttpProxyAsync(string serial, CancellationToken ct = default)
    {
        var res = await RunShellAsync(serial, "settings put global http_proxy :0", 8000, ct);
        return (res.Success, res.Success ? "全局 HTTP 代理已清除" : TranslateError(res.CombinedOutput));
    }

    public Task<ProcessResult> SetLayoutBoundsAsync(string serial, bool enabled, CancellationToken ct = default)
        => RunShellAsync(serial, $"setprop debug.layout {(enabled ? "true" : "false")} && service call activity 1599295570", 6000, ct);

    public Task<ProcessResult> SetShowTouchesAsync(string serial, bool enabled, CancellationToken ct = default)
        => RunShellAsync(serial, $"settings put system show_touches {(enabled ? 1 : 0)}", 6000, ct);

    public Task<ProcessResult> SetPointerLocationAsync(string serial, bool enabled, CancellationToken ct = default)
        => RunShellAsync(serial, $"settings put system pointer_location {(enabled ? 1 : 0)}", 6000, ct);

    public Task<ProcessResult> SetStayAwakeAsync(string serial, bool enabled, CancellationToken ct = default)
        => RunShellAsync(serial, $"settings put global stay_on_while_plugged_in {(enabled ? 7 : 0)}", 6000, ct);

    public async Task<(bool Success, string Message)> SetResolutionAsync(string serial, string size, CancellationToken ct = default)
    {
        var s = size.Trim().ToLowerInvariant();
        if (!Regex.IsMatch(s, @"^\d{3,4}x\d{3,4}$"))
            return (false, "分辨率格式应为 宽x高（例如 1920x1080 或 1280x720）");
        var res = await RunShellAsync(serial, $"wm size {s}", 6000, ct);
        return (res.Success, res.Success ? $"分辨率已修改为 {s}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> ResetResolutionAsync(string serial, CancellationToken ct = default)
    {
        var res = await RunShellAsync(serial, "wm size reset", 6000, ct);
        return (res.Success, res.Success ? "分辨率已恢复默认" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> SetDpiAsync(string serial, int dpi, CancellationToken ct = default)
    {
        if (dpi is < 80 or > 800)
            return (false, "DPI 建议范围在 80 ~ 800 之间");
        var res = await RunShellAsync(serial, $"wm density {dpi}", 6000, ct);
        return (res.Success, res.Success ? $"DPI 已修改为 {dpi}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> ResetDpiAsync(string serial, CancellationToken ct = default)
    {
        var res = await RunShellAsync(serial, "wm density reset", 6000, ct);
        return (res.Success, res.Success ? "DPI 已恢复默认" : TranslateError(res.CombinedOutput));
    }

    public async Task<List<AppInfo>> GetPackagesAsync(string serial, CancellationToken ct = default)
    {
        var allTask = RunShellAsync(serial, "pm list packages -f", 20000, ct);
        var sysTask = RunShellAsync(serial, "pm list packages -s", 15000, ct);
        var disTask = RunShellAsync(serial, "pm list packages -d", 15000, ct);
        await Task.WhenAll(allTask, sysTask, disTask);

        if (!allTask.Result.Success)
            throw new InvalidOperationException(TranslateError(allTask.Result.CombinedOutput));

        var systemSet = ParseSimplePackageSet(sysTask.Result.StdOut);
        var disabledSet = ParseSimplePackageSet(disTask.Result.StdOut);

        var list = new List<AppInfo>();
        foreach (var rawLine in allTask.Result.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("package:", StringComparison.Ordinal)) continue;
            var body = line[8..];
            var eqIdx = body.LastIndexOf('=');
            if (eqIdx <= 0) continue;

            var apkPath = body[..eqIdx].Trim();
            var pkgName = body[(eqIdx + 1)..].Trim();
            if (string.IsNullOrEmpty(pkgName)) continue;

            list.Add(new AppInfo
            {
                PackageName = pkgName,
                ApkPath = apkPath,
                IsSystem = systemSet.Contains(pkgName),
                IsDisabled = disabledSet.Contains(pkgName)
            });
        }

        return list.OrderBy(a => a.IsSystem).ThenBy(a => a.PackageName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<(bool Success, string Message)> InstallApkAsync(
        string serial,
        string apkPath,
        bool replace = true,
        bool downgrade = true,
        bool grantPermissions = true,
        int sdkInt = 0,
        CancellationToken ct = default)
    {
        var flags = new List<string>();
        if (replace) flags.Add("-r");
        if (downgrade) flags.Add("-d");
        // -g (grant runtime permissions) only exists on Android 6.0 (API 23)+
        if (grantPermissions && (sdkInt == 0 || sdkInt >= 23)) flags.Add("-g");

        var flagStr = string.Join(' ', flags);
        var res = await RunDeviceAsync(serial, $"install {flagStr} \"{apkPath}\"", 180000, ct);
        var output = res.CombinedOutput;
        var ok = res.Success && output.Contains("Success", StringComparison.OrdinalIgnoreCase);
        return (ok, ok ? $"安装成功：{Path.GetFileName(apkPath)}" : TranslateError(output));
    }

    public async Task<(bool Success, string Message)> LaunchAppAsync(string serial, string packageName, CancellationToken ct = default)
    {
        // Try TV Leanback launcher first, then standard phone launcher
        var res = await RunShellAsync(serial,
            $"monkey -p {packageName} -c android.intent.category.LEANBACK_LAUNCHER 1", 10000, ct);
        if (res.Success && !res.StdOut.Contains("No activities found", StringComparison.OrdinalIgnoreCase))
            return (true, $"已尝试启动 {packageName} (TV 模式)");

        var res2 = await RunShellAsync(serial,
            $"monkey -p {packageName} -c android.intent.category.LAUNCHER 1", 10000, ct);
        if (res2.Success && !res2.StdOut.Contains("No activities found", StringComparison.OrdinalIgnoreCase))
            return (true, $"已启动 {packageName}");

        return (false, $"未找到 {packageName} 的可启动入口");
    }

    public async Task<(bool Success, string Message)> UninstallAppAsync(string serial, string packageName, CancellationToken ct = default)
    {
        var res = await RunDeviceAsync(serial, $"uninstall {packageName}", 30000, ct);
        var ok = res.Success && res.CombinedOutput.Contains("Success", StringComparison.OrdinalIgnoreCase);
        return (ok, ok ? $"已卸载 {packageName}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> DisableAppAsync(string serial, string packageName, CancellationToken ct = default)
    {
        var res = await RunShellAsync(serial, $"pm disable-user --user 0 {packageName}", 10000, ct);
        if (!res.Success)
        {
            // Fallback for Android 4.4/5.0
            res = await RunShellAsync(serial, $"pm disable {packageName}", 10000, ct);
        }
        return (res.Success, res.Success ? $"已停用 {packageName}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> EnableAppAsync(string serial, string packageName, CancellationToken ct = default)
    {
        var res = await RunShellAsync(serial, $"pm enable {packageName}", 10000, ct);
        return (res.Success, res.Success ? $"已恢复启用 {packageName}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> ClearAppDataAsync(string serial, string packageName, CancellationToken ct = default)
    {
        var res = await RunShellAsync(serial, $"pm clear {packageName}", 15000, ct);
        var ok = res.Success && res.CombinedOutput.Contains("Success", StringComparison.OrdinalIgnoreCase);
        return (ok, ok ? $"已清除数据：{packageName}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> ForceStopAppAsync(string serial, string packageName, CancellationToken ct = default)
    {
        var res = await RunShellAsync(serial, $"am force-stop {packageName}", 10000, ct);
        return (res.Success, res.Success ? $"已强行停止：{packageName}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> ExtractApkAsync(string serial, AppInfo app, string localPath, CancellationToken ct = default)
    {
        var apkPath = app.ApkPath;
        if (string.IsNullOrEmpty(apkPath))
        {
            var pathRes = await RunShellAsync(serial, $"pm path {app.PackageName}", 8000, ct);
            var first = pathRes.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(l => l.StartsWith("package:"));
            if (first != null) apkPath = first[8..].Trim();
        }

        if (string.IsNullOrEmpty(apkPath))
            return (false, "未能获取 APK 路径");

        var pull = await RunDeviceAsync(serial, $"pull \"{apkPath}\" \"{localPath}\"", 120000, ct);
        return (pull.Success, pull.Success ? $"已提取 APK 到：{localPath}" : TranslateError(pull.CombinedOutput));
    }

    public async Task<string> GetHomeLaunchersAsync(string serial, CancellationToken ct = default)
    {
        var res = await RunShellAsync(serial,
            "cmd package query-activities -a android.intent.action.MAIN -c android.intent.category.HOME", 10000, ct);
        if (res.Success && !string.IsNullOrWhiteSpace(res.StdOut))
        {
            var pkgs = Regex.Matches(res.StdOut, @"packageName=([a-zA-Z0-9._]+)")
                .Select(m => m.Groups[1].Value).Distinct().ToList();
            if (pkgs.Count > 0) return string.Join(Environment.NewLine, pkgs);
        }

        var fallback = await RunShellAsync(serial, "pm list packages | grep -i -E 'launcher|home'", 8000, ct);
        return fallback.StdOut.Trim();
    }

    public Task<ProcessResult> OpenLauncherChooserAsync(string serial, CancellationToken ct = default)
        => RunShellAsync(serial, "am start -a android.intent.action.MAIN -c android.intent.category.HOME", 8000, ct);

    public async Task<List<RemoteFileItem>> ListDirectoryAsync(string serial, string remotePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(remotePath)) remotePath = "/sdcard/";
        if (!remotePath.EndsWith('/')) remotePath += "/";

        var res = await RunShellAsync(serial, $"ls -la \"{remotePath}\"", 15000, ct);
        if (!res.Success && string.IsNullOrWhiteSpace(res.StdOut))
            throw new InvalidOperationException(TranslateError(res.CombinedOutput));

        var items = new List<RemoteFileItem>();
        foreach (var rawLine in res.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("total ", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Length < 10) continue;
            if (line[0] != 'd' && line[0] != '-' && line[0] != 'l') continue;

            // Match standard toybox/toolbox ls -la output
            var match = Regex.Match(line,
                @"^([dl\-][rwxstST\-]{9})\s+(?:\d+\s+)?\S+\s+\S+\s+(\d+)?\s*(\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2})\s+(.+)$");

            string perms, sizeStr, timeStr, name;
            bool isDir;

            if (match.Success)
            {
                perms = match.Groups[1].Value;
                isDir = perms.StartsWith('d');
                sizeStr = isDir ? string.Empty : FormatBytes(match.Groups[2].Value);
                timeStr = match.Groups[3].Value;
                name = match.Groups[4].Value;
            }
            else
            {
                // Fallback for older toolbox outputs
                var parts = Regex.Split(line, @"\s+", RegexOptions.None);
                if (parts.Length < 6) continue;
                perms = parts[0];
                isDir = perms.StartsWith('d');
                var dateIdx = Array.FindIndex(parts, p => Regex.IsMatch(p, @"^\d{4}-\d{2}-\d{2}$"));
                if (dateIdx > 0 && dateIdx + 2 < parts.Length)
                {
                    timeStr = $"{parts[dateIdx]} {parts[dateIdx + 1]}";
                    name = string.Join(' ', parts[(dateIdx + 2)..]);
                    sizeStr = isDir ? string.Empty : FormatBytes(parts[dateIdx - 1]);
                }
                else
                {
                    continue;
                }
            }

            // Strip symlink arrow target if present
            if (perms.StartsWith('l'))
            {
                var arrowIdx = name.IndexOf(" -> ", StringComparison.Ordinal);
                if (arrowIdx > 0) name = name[..arrowIdx];
                isDir = true;
            }

            if (name is "." or "..") continue;

            items.Add(new RemoteFileItem
            {
                Name = name,
                FullPath = $"{remotePath}{name}{(isDir ? "/" : "")}",
                IsDirectory = isDir,
                Permissions = perms,
                SizeText = sizeStr,
                ModifiedTime = timeStr
            });
        }

        return items.OrderByDescending(i => i.IsDirectory)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<(bool Success, string Message)> PushAsync(string serial, string localPath, string remoteDir, CancellationToken ct = default)
    {
        var res = await RunDeviceAsync(serial, $"push \"{localPath}\" \"{remoteDir}\"", 180000, ct);
        return (res.Success, res.Success ? $"已上传：{Path.GetFileName(localPath)}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> PullAsync(string serial, string remotePath, string localPath, CancellationToken ct = default)
    {
        var res = await RunDeviceAsync(serial, $"pull \"{remotePath.TrimEnd('/')}\" \"{localPath}\"", 180000, ct);
        return (res.Success, res.Success ? $"已下载到：{localPath}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> DeleteRemoteAsync(string serial, string remotePath, bool isDirectory, CancellationToken ct = default)
    {
        var cmd = isDirectory ? $"rm -rf \"{remotePath.TrimEnd('/')}\"" : $"rm -f \"{remotePath}\"";
        var res = await RunShellAsync(serial, cmd, 15000, ct);
        return (res.Success, res.Success ? $"已删除：{remotePath}" : TranslateError(res.CombinedOutput));
    }

    public async Task<(bool Success, string Message)> MakeDirectoryAsync(string serial, string remoteDir, CancellationToken ct = default)
    {
        var res = await RunShellAsync(serial, $"mkdir -p \"{remoteDir}\"", 10000, ct);
        return (res.Success, res.Success ? $"已创建目录：{remoteDir}" : TranslateError(res.CombinedOutput));
    }

    public static string GetLocalLanIp() => LanScanner.GetBestLocalLanIp();

    public static string TranslateError(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "操作失败（无输出）";
        if (raw.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
            return "设备未授权：请在手机/电视屏幕上勾选并允许 USB 调试。";
        if (raw.Contains("device offline", StringComparison.OrdinalIgnoreCase))
            return "设备离线：请尝试重新插拔数据线，或点击右上角“重启 ADB”。";
        if (raw.Contains("INSTALL_FAILED_VERSION_DOWNGRADE", StringComparison.OrdinalIgnoreCase))
            return "安装失败：已存在更高版本应用（可勾选降级安装 -d，或先卸载原应用）。";
        if (raw.Contains("INSTALL_FAILED_TEST_ONLY", StringComparison.OrdinalIgnoreCase))
            return "安装失败：该 APK 为 test-only 包，需要命令行添加 -t 参数安装。";
        if (raw.Contains("INSTALL_FAILED_NO_MATCHING_ABIS", StringComparison.OrdinalIgnoreCase))
            return "安装失败：CPU 架构不匹配（例如 32 位电视盒子无法安装纯 64 位 APK）。";
        if (raw.Contains("INSTALL_FAILED_INSUFFICIENT_STORAGE", StringComparison.OrdinalIgnoreCase))
            return "安装失败：设备存储空间不足。";
        if (raw.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE", StringComparison.OrdinalIgnoreCase))
            return "安装失败：签名不一致，请先卸载设备上已有的同名应用。";
        if (raw.Contains("cannot connect to", StringComparison.OrdinalIgnoreCase))
            return $"无法连接目标设备：{raw.Trim()}（请确认设备与电脑在同一局域网且已开启网络 ADB）。";
        if (raw.Contains("Read-only file system", StringComparison.OrdinalIgnoreCase))
            return "操作失败：目标分区为只读文件系统（可能需要 Root 权限）。";
        return raw.Trim();
    }

    private static HashSet<string> ParseSimplePackageSet(string output)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.StartsWith("package:", StringComparison.Ordinal))
                set.Add(line[8..].Trim());
        }
        return set;
    }

    private static (string Package, string Activity, string Raw) ParseComponent(string text)
    {
        var m = Regex.Match(text, @"([a-zA-Z0-9._]+)/([a-zA-Z0-9._$]+)");
        if (!m.Success) return (string.Empty, string.Empty, string.Empty);
        var pkg = m.Groups[1].Value;
        var act = m.Groups[2].Value;
        if (act.StartsWith('.')) act = pkg + act;
        return (pkg, act, m.Value);
    }

    private static bool IsValidPng(byte[] bytes)
        => bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;

    private static string EscapeForDoubleQuotes(string s)
        => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string FormatBytes(string raw)
    {
        if (!long.TryParse(raw, out var b)) return raw;
        if (b < 1024) return $"{b} B";
        if (b < 1024 * 1024) return $"{b / 1024.0:F1} KB";
        if (b < 1024 * 1024 * 1024) return $"{b / 1024.0 / 1024.0:F1} MB";
        return $"{b / 1024.0 / 1024.0 / 1024.0:F2} GB";
    }
}
