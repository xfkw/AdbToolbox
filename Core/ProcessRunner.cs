using System.Diagnostics;
using System.IO;
using System.Text;

namespace AdbToolbox.Core;

public record ProcessResult(int ExitCode, string StdOut, string StdErr, bool TimedOut = false, bool Cancelled = false)
{
    public bool Success => ExitCode == 0 && !TimedOut && !Cancelled;
    public string CombinedOutput => string.IsNullOrWhiteSpace(StdErr)
        ? StdOut.Trim()
        : string.IsNullOrWhiteSpace(StdOut)
            ? StdErr.Trim()
            : $"{StdOut.Trim()}{Environment.NewLine}{StdErr.Trim()}";
}

public static class ProcessRunner
{
    private static readonly List<Process> TrackedProcesses = new();
    private static readonly object TrackLock = new();

    public static async Task<ProcessResult> RunAsync(
        string fileName,
        string arguments,
        int timeoutMs = 15000,
        CancellationToken ct = default)
    {
        using var process = CreateHiddenProcess(fileName, arguments);
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return new ProcessResult(-1, string.Empty, $"无法启动进程 {fileName}: {ex.Message}");
        }

        var stdOutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stdErrTask = process.StandardError.ReadToEndAsync(ct);

        using var timeoutCts = timeoutMs > 0
            ? new CancellationTokenSource(timeoutMs)
            : new CancellationTokenSource();
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        try
        {
            await process.WaitForExitAsync(linkedCts.Token);
            var outputs = await Task.WhenAll(stdOutTask, stdErrTask);
            return new ProcessResult(process.ExitCode, outputs[0], outputs[1]);
        }
        catch (OperationCanceledException)
        {
            TryKillTree(process);
            if (ct.IsCancellationRequested)
                return new ProcessResult(-2, string.Empty, "操作已取消", Cancelled: true);
            return new ProcessResult(-3, string.Empty, $"命令执行超时（>{timeoutMs / 1000}s）", TimedOut: true);
        }
        catch (Exception ex)
        {
            TryKillTree(process);
            return new ProcessResult(-1, string.Empty, ex.Message);
        }
    }

    public static async Task<(bool Success, byte[] Data, string Error)> RunBinaryAsync(
        string fileName,
        string arguments,
        int timeoutMs = 20000,
        CancellationToken ct = default)
    {
        using var process = CreateHiddenProcess(fileName, arguments);
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return (false, Array.Empty<byte>(), $"无法启动进程 {fileName}: {ex.Message}");
        }

        using var ms = new MemoryStream();
        using var timeoutCts = new CancellationTokenSource(timeoutMs);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        try
        {
            var copyTask = process.StandardOutput.BaseStream.CopyToAsync(ms, linkedCts.Token);
            var errTask = process.StandardError.ReadToEndAsync(linkedCts.Token);
            await Task.WhenAll(copyTask, errTask);
            await process.WaitForExitAsync(linkedCts.Token);
            return (process.ExitCode == 0, ms.ToArray(), errTask.Result);
        }
        catch (OperationCanceledException)
        {
            TryKillTree(process);
            return (false, Array.Empty<byte>(), ct.IsCancellationRequested ? "操作已取消" : "命令执行超时");
        }
        catch (Exception ex)
        {
            TryKillTree(process);
            return (false, Array.Empty<byte>(), ex.Message);
        }
    }

    public static async Task RunStreamingAsync(
        string fileName,
        string arguments,
        Action<string> onLine,
        CancellationToken ct)
    {
        using var process = CreateHiddenProcess(fileName, arguments);
        process.Start();
        TrackProcess(process);

        try
        {
            using var reg = ct.Register(() => TryKillTree(process));
            while (!ct.IsCancellationRequested)
            {
                var line = await process.StandardOutput.ReadLineAsync();
                if (line == null) break;
                onLine(line);
            }
        }
        catch
        {
            // Stream closed / cancelled
        }
        finally
        {
            TryKillTree(process);
            UntrackProcess(process);
        }
    }

    public static Process StartDetached(string fileName, string arguments, string? workingDirectory = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
                ? Path.GetDirectoryName(fileName) ?? AppDomain.CurrentDomain.BaseDirectory
                : workingDirectory
        };
        var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"无法启动 {fileName}");
        process.EnableRaisingEvents = true;
        TrackProcess(process);
        process.Exited += (_, _) => UntrackProcess(process);
        return process;
    }

    public static void CleanupTrackedProcesses()
    {
        List<Process> snapshot;
        lock (TrackLock)
        {
            snapshot = TrackedProcesses.ToList();
            TrackedProcesses.Clear();
        }

        foreach (var p in snapshot)
        {
            TryKillTree(p);
        }
    }

    private static void TrackProcess(Process p)
    {
        lock (TrackLock)
        {
            TrackedProcesses.Add(p);
        }
    }

    private static void UntrackProcess(Process p)
    {
        lock (TrackLock)
        {
            TrackedProcesses.Remove(p);
        }
    }

    private static Process CreateHiddenProcess(string fileName, string arguments)
    {
        return new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            }
        };
    }

    public static void TryKillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Process may already have exited
        }
    }
}
