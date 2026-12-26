using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;

namespace AdbToolbox.Core;

public record UpdateCheckResult(
    bool HasUpdate,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseNotes,
    string ReleasePageUrl,
    string? DownloadUrl,
    string? AssetName,
    string? Error = null);

public static class UpdateService
{
    public const string RepoOwner = "xfkw";
    public const string RepoName = "AdbToolbox";
    public const string RepoUrl = "https://github.com/xfkw/AdbToolbox";
    public const string LatestReleaseApi = "https://api.github.com/repos/xfkw/AdbToolbox/releases/latest";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AdbToolbox/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version CurrentVersionObj
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? new Version(1, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    public static string CurrentVersionText => $"v{CurrentVersionObj.Major}.{CurrentVersionObj.Minor}.{CurrentVersionObj.Build}";

    public static async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken ct = default)
    {
        try
        {
            using var resp = await Http.GetAsync(LatestReleaseApi, ct);
            if (!resp.IsSuccessStatusCode)
            {
                // GitHub unauthenticated API is rate-limited (403/429) on shared proxy/NAT IPs.
                // Fallback to the zero-rate-limit web redirect on /releases/latest.
                if (resp.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests)
                {
                    var fallback = await CheckViaWebRedirectAsync(ct);
                    if (fallback.Error == null)
                        return fallback;
                }

                var errMsg = resp.StatusCode == System.Net.HttpStatusCode.NotFound
                    ? "仓库尚未发布任何 Release 版本"
                    : $"检查更新失败 (HTTP {(int)resp.StatusCode})";
                return new UpdateCheckResult(false, CurrentVersionText, CurrentVersionText, string.Empty, RepoUrl, null, null, errMsg);
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "v0.0.0" : "v0.0.0";
            var notes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;
            var htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? RepoUrl : RepoUrl;

            string? downloadUrl = null;
            string? assetName = null;
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        assetName = name;
                        downloadUrl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() : null;
                        break;
                    }
                }
            }

            var latestVer = ParseVersion(tagName);
            var hasUpdate = latestVer > CurrentVersionObj;
            return new UpdateCheckResult(hasUpdate, CurrentVersionText, tagName, notes, htmlUrl, downloadUrl, assetName);
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult(false, CurrentVersionText, CurrentVersionText, string.Empty, RepoUrl, null, null, "检查更新超时，请检查网络连接");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, CurrentVersionText, CurrentVersionText, string.Empty, RepoUrl, null, null, $"检查更新失败：{ex.Message}");
        }
    }

    private static async Task<UpdateCheckResult> CheckViaWebRedirectAsync(CancellationToken ct)
    {
        const string latestWebUrl = $"{RepoUrl}/releases/latest";
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AdbToolbox/1.0");

            using var resp = await client.GetAsync(latestWebUrl, ct);
            var location = resp.Headers.Location?.ToString();
            if (string.IsNullOrWhiteSpace(location))
                return new UpdateCheckResult(false, CurrentVersionText, CurrentVersionText, string.Empty, RepoUrl, null, null, "未能获取最新版本跳转地址");

            const string marker = "/releases/tag/";
            var idx = location.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                return new UpdateCheckResult(false, CurrentVersionText, CurrentVersionText, string.Empty, RepoUrl, null, null, "未能解析最新版本号");

            var tagName = location[(idx + marker.Length)..].Trim().Trim('/');
            var assetName = $"AdbToolbox-{tagName}-win-x64.zip";
            var downloadUrl = $"{RepoUrl}/releases/download/{tagName}/{assetName}";
            var releasePageUrl = location.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? location
                : $"https://github.com{location}";

            var latestVer = ParseVersion(tagName);
            var hasUpdate = latestVer > CurrentVersionObj;
            var notes = hasUpdate
                ? "已通过 GitHub 发布页检测到新版本，点击「立即更新」即可下载并自动重启。"
                : string.Empty;

            return new UpdateCheckResult(hasUpdate, CurrentVersionText, tagName, notes, releasePageUrl, downloadUrl, assetName);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, CurrentVersionText, CurrentVersionText, string.Empty, RepoUrl, null, null, ex.Message);
        }
    }

    public static async Task<(bool Success, string Message)> DownloadAndApplyUpdateAsync(
        string downloadUrl,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var workDir = Path.Combine(Path.GetTempPath(), "AdbToolbox_update");
        var zipPath = Path.Combine(workDir, "update.zip");
        var extractDir = Path.Combine(workDir, "extracted");

        try
        {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);

            using var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            dlClient.DefaultRequestHeaders.UserAgent.ParseAdd("AdbToolbox/1.0");

            using var resp = await dlClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            var totalBytes = resp.Content.Headers.ContentLength ?? -1L;
            await using (var remoteStream = await resp.Content.ReadAsStreamAsync(ct))
            await using (var localStream = File.Create(zipPath))
            {
                var buffer = new byte[81920];
                long readTotal = 0;
                int read;
                while ((read = await remoteStream.ReadAsync(buffer, ct)) > 0)
                {
                    await localStream.WriteAsync(buffer.AsMemory(0, read), ct);
                    readTotal += read;
                    if (totalBytes > 0)
                        progress?.Report(readTotal * 100.0 / totalBytes);
                }
            }

            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

            var targetDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            var exePath = Path.Combine(targetDir, "AdbToolbox.exe");
            var scriptPath = Path.Combine(workDir, "apply_update.cmd");

            var script = $"""
                @echo off
                chcp 65001 >nul
                timeout /t 2 /nobreak >nul
                xcopy "{extractDir}\*" "{targetDir}\" /E /Y /Q >nul
                start "" "{exePath}"
                timeout /t 1 /nobreak >nul
                rmdir /s /q "{workDir}"
                """;
            await File.WriteAllTextAsync(scriptPath, script, System.Text.Encoding.UTF8, ct);

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            Application.Current?.Dispatcher.Invoke(() => Application.Current.Shutdown());
            return (true, "更新包已下载，正在重启应用更新...");
        }
        catch (Exception ex)
        {
            return (false, $"下载或应用更新失败：{ex.Message}");
        }
    }

    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch errors
        }
    }

    private static Version ParseVersion(string tag)
    {
        var clean = tag.Trim().TrimStart('v', 'V');
        var dashIdx = clean.IndexOf('-');
        if (dashIdx > 0) clean = clean[..dashIdx];
        if (Version.TryParse(clean, out var v))
            return new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));
        return new Version(0, 0, 0);
    }
}
