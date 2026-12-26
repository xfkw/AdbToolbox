using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using AdbToolbox.Core;
using AdbToolbox.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace AdbToolbox.ViewModels;

public partial class ConsoleLogcatViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly List<string> _logBuffer = new();
    private readonly List<string> _commandHistory = new();
    private int _historyIndex = -1;
    private CancellationTokenSource? _logcatCts;
    private const int MaxLogLines = 2000;
    private const int MaxHistoryItems = 50;

    public ObservableCollection<CommandSnippet> Snippets { get; } = new();

    [ObservableProperty]
    private string _commandInput = string.Empty;

    [ObservableProperty]
    private bool _runAsShell = true;

    [ObservableProperty]
    private bool _applyToAllDevices;

    [ObservableProperty]
    private string _commandOutput = string.Empty;

    [ObservableProperty]
    private string _newSnippetName = string.Empty;

    [ObservableProperty]
    private string _newSnippetCommand = string.Empty;

    [ObservableProperty]
    private bool _isLogcatRunning;

    [ObservableProperty]
    private bool _isLogcatPaused;

    [ObservableProperty]
    private string _logcatFilter = string.Empty;

    [ObservableProperty]
    private string _logcatLevel = "V";

    [ObservableProperty]
    private string _logcatText = string.Empty;

    public ConsoleLogcatViewModel(MainViewModel main)
    {
        _main = main;
        ReloadSnippets();
    }

    public void ReloadSnippets()
    {
        Snippets.Clear();
        foreach (var s in _main.ConfigService.Config.Snippets)
            Snippets.Add(s);
    }

    public void OnDeviceChanged(AdbDevice? device)
    {
        if (IsLogcatRunning)
            StopLogcat();
    }

    public void NavigateHistoryUp()
    {
        if (_commandHistory.Count == 0) return;
        if (_historyIndex < _commandHistory.Count - 1)
            _historyIndex++;
        CommandInput = _commandHistory[_historyIndex];
    }

    public void NavigateHistoryDown()
    {
        if (_historyIndex <= 0)
        {
            _historyIndex = -1;
            CommandInput = string.Empty;
            return;
        }
        _historyIndex--;
        CommandInput = _commandHistory[_historyIndex];
    }

    [RelayCommand]
    public async Task ExecuteCommandAsync()
    {
        var targets = ApplyToAllDevices
            ? _main.Devices.Where(d => d.IsOnline).ToList()
            : (_main.RequireOnlineDevice() is { } d ? new List<AdbDevice> { d } : new List<AdbDevice>());

        if (targets.Count == 0)
        {
            if (ApplyToAllDevices) _main.SetStatus("当前没有已连接的在线设备");
            return;
        }

        var cmd = CommandInput.Trim();
        if (string.IsNullOrEmpty(cmd)) return;

        // Record history (deduplicated at top)
        _commandHistory.Remove(cmd);
        _commandHistory.Insert(0, cmd);
        if (_commandHistory.Count > MaxHistoryItems)
            _commandHistory.RemoveAt(_commandHistory.Count - 1);
        _historyIndex = -1;

        await _main.RunBusyAsync(
            targets.Count == 1 ? "正在执行命令..." : $"正在向 {targets.Count} 台设备批量执行命令...",
            async ct =>
            {
                var sb = new StringBuilder();
                int okCount = 0;
                foreach (var dev in targets)
                {
                    var res = RunAsShell
                        ? await _main.AdbService.RunShellAsync(dev.Serial, cmd, 30000, ct)
                        : await _main.AdbService.RunDeviceAsync(dev.Serial, cmd, 30000, ct);
                    if (res.Success) okCount++;

                    var prefix = targets.Count > 1 ? $"[{dev.DisplayName}] " : string.Empty;
                    sb.AppendLine($"> {prefix}{(RunAsShell ? "adb shell " : "adb ")}{cmd}");
                    sb.AppendLine(string.IsNullOrWhiteSpace(res.CombinedOutput) ? "(无输出)" : res.CombinedOutput);
                    sb.AppendLine();
                }

                CommandOutput = sb + CommandOutput;
                _main.SetStatus(targets.Count == 1
                    ? (okCount == 1 ? "命令执行完成" : "命令执行失败（见输出）")
                    : $"批量命令完成：成功 {okCount}/{targets.Count}");
            });
    }

    [RelayCommand]
    public async Task RunSnippetAsync(CommandSnippet? snippet)
    {
        if (snippet == null) return;
        CommandInput = snippet.Command;
        RunAsShell = snippet.IsShell;
        await ExecuteCommandAsync();
    }

    [RelayCommand]
    public void AddSnippet()
    {
        if (string.IsNullOrWhiteSpace(NewSnippetName) || string.IsNullOrWhiteSpace(NewSnippetCommand))
        {
            _main.SetStatus("请填写快捷命令名称和内容");
            return;
        }

        _main.ConfigService.Config.Snippets.Add(new CommandSnippet
        {
            Name = NewSnippetName.Trim(),
            Command = NewSnippetCommand.Trim(),
            IsShell = RunAsShell,
            Category = "自定义"
        });
        _main.ConfigService.Save();
        ReloadSnippets();
        NewSnippetName = string.Empty;
        NewSnippetCommand = string.Empty;
        _main.SetStatus("已添加快捷命令");
    }

    [RelayCommand]
    public void DeleteSnippet(CommandSnippet? snippet)
    {
        if (snippet == null) return;
        _main.ConfigService.Config.Snippets.Remove(snippet);
        _main.ConfigService.Save();
        ReloadSnippets();
    }

    [RelayCommand]
    public void ClearCommandOutput() => CommandOutput = string.Empty;

    [RelayCommand]
    public void ToggleLogcat()
    {
        if (IsLogcatRunning)
            StopLogcat();
        else
            StartLogcat();
    }

    public void StartLogcat()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        var adb = _main.AdbService.AdbPath;
        if (string.IsNullOrEmpty(adb))
        {
            _main.SetStatus("未找到 adb.exe");
            return;
        }

        StopLogcat();
        _logcatCts = new CancellationTokenSource();
        IsLogcatRunning = true;
        IsLogcatPaused = false;
        _main.SetStatus("Logcat 实时日志已开启");

        var level = LogcatLevel switch
        {
            "D" => "*:D",
            "I" => "*:I",
            "W" => "*:W",
            "E" => "*:E",
            _ => "*:V"
        };

        var ct = _logcatCts.Token;
        _ = Task.Run(async () =>
        {
            await ProcessRunner.RunStreamingAsync(
                adb,
                $"-s \"{dev.Serial}\" logcat -v time {level}",
                line =>
                {
                    if (IsLogcatPaused) return;
                    var filter = LogcatFilter;
                    if (!string.IsNullOrEmpty(filter) &&
                        !line.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        return;

                    lock (_logBuffer)
                    {
                        _logBuffer.Add(line);
                        if (_logBuffer.Count > MaxLogLines)
                            _logBuffer.RemoveRange(0, _logBuffer.Count - MaxLogLines);
                    }
                },
                ct);

            Application.Current?.Dispatcher.Invoke(() => IsLogcatRunning = false);
        }, ct);

        _ = FlushLogBufferLoopAsync(ct);
    }

    private async Task FlushLogBufferLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(250, ct).ConfigureAwait(false);
            string snapshot;
            lock (_logBuffer)
            {
                if (_logBuffer.Count == 0) continue;
                var sb = new StringBuilder(_logBuffer.Count * 64);
                foreach (var l in _logBuffer)
                    sb.AppendLine(l);
                snapshot = sb.ToString();
            }

            Application.Current?.Dispatcher.BeginInvoke(() => LogcatText = snapshot);
        }
    }

    public void StopLogcat()
    {
        _logcatCts?.Cancel();
        _logcatCts?.Dispose();
        _logcatCts = null;
        IsLogcatRunning = false;
    }

    [RelayCommand]
    public void ClearLogcat()
    {
        lock (_logBuffer)
        {
            _logBuffer.Clear();
        }
        LogcatText = string.Empty;
    }

    [RelayCommand]
    public async Task ExportLogcatAsync()
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出 Logcat 日志",
            Filter = "文本文件 (*.txt)|*.txt",
            FileName = $"logcat_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
        };
        if (dialog.ShowDialog() != true) return;

        await File.WriteAllTextAsync(dialog.FileName, LogcatText);
        _main.SetStatus($"日志已导出到：{dialog.FileName}");
    }
}
