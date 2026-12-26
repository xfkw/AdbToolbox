using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AdbToolbox.Models;

namespace AdbToolbox.Core;

public class AppIconService
{
    private readonly AdbService _adb;
    private readonly string _cacheDir;
    private const long MaxAutoPullBytes = 60L * 1024 * 1024; // Skip APKs > 60MB during auto scan

    public AppIconService(AdbService adb)
    {
        _adb = adb;
        _cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AdbToolbox", "icon_cache");
        Directory.CreateDirectory(_cacheDir);
    }

    private string GetCachePath(string packageName)
    {
        var safe = Regex.Replace(packageName, @"[^a-zA-Z0-9._-]", "_");
        return Path.Combine(_cacheDir, $"{safe}.png");
    }

    public ImageSource? TryLoadCachedIcon(string packageName)
    {
        try
        {
            var path = GetCachePath(packageName);
            if (!File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            return DecodeFrozenBitmap(bytes);
        }
        catch
        {
            return null;
        }
    }

    public async Task<ImageSource?> FetchAndCacheIconAsync(string serial, AppInfo app, CancellationToken ct)
    {
        var cached = TryLoadCachedIcon(app.PackageName);
        if (cached != null) return cached;

        var apkPath = app.ApkPath;
        if (string.IsNullOrEmpty(apkPath))
        {
            var pathRes = await _adb.RunShellAsync(serial, $"pm path {app.PackageName}", 6000, ct);
            var first = pathRes.StdOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(l => l.StartsWith("package:"));
            if (first != null) apkPath = first[8..].Trim();
        }
        if (string.IsNullOrEmpty(apkPath)) return null;

        // Check APK size first so large games don't stall icon loading
        var sizeRes = await _adb.RunShellAsync(serial, $"stat -c %s \"{apkPath}\" 2>/dev/null || ls -l \"{apkPath}\"", 5000, ct);
        if (TryParseRemoteSize(sizeRes.StdOut, out var sizeBytes) && sizeBytes > MaxAutoPullBytes)
            return null;

        var tempApk = Path.Combine(Path.GetTempPath(), $"adbtoolbox_icon_{Guid.NewGuid():N}.apk");
        try
        {
            var pull = await _adb.RunDeviceAsync(serial, $"pull \"{apkPath}\" \"{tempApk}\"", 25000, ct);
            if (!pull.Success || !File.Exists(tempApk)) return null;

            var iconBytes = ExtractBestIconFromApk(tempApk);
            if (iconBytes == null || iconBytes.Length == 0) return null;

            var img = DecodeFrozenBitmap(iconBytes);
            if (img == null) return null;

            // Cache normalized PNG bytes
            try
            {
                await File.WriteAllBytesAsync(GetCachePath(app.PackageName), iconBytes, ct);
            }
            catch
            {
                // Ignore disk cache write failure
            }

            return img;
        }
        catch
        {
            return null;
        }
        finally
        {
            try { if (File.Exists(tempApk)) File.Delete(tempApk); } catch { }
        }
    }

    public async Task LoadIconsBatchAsync(
        string serial,
        IEnumerable<AppInfo> apps,
        Action<AppInfo, ImageSource> onLoaded,
        CancellationToken ct)
    {
        var uncached = new List<AppInfo>();
        foreach (var app in apps)
        {
            if (ct.IsCancellationRequested) return;
            var cached = TryLoadCachedIcon(app.PackageName);
            if (cached != null)
                onLoaded(app, cached);
            else
                uncached.Add(app);
        }

        using var sem = new SemaphoreSlim(2);
        var tasks = uncached.Select(async app =>
        {
            await sem.WaitAsync(ct);
            try
            {
                if (ct.IsCancellationRequested) return;
                var img = await FetchAndCacheIconAsync(serial, app, ct);
                if (img != null && !ct.IsCancellationRequested)
                    onLoaded(app, img);
            }
            catch
            {
                // Ignore individual icon failure
            }
            finally
            {
                sem.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    private static byte[]? ExtractBestIconFromApk(string apkFilePath)
    {
        using var zip = ZipFile.OpenRead(apkFilePath);
        ZipArchiveEntry? bestEntry = null;
        int bestScore = 0;

        foreach (var entry in zip.Entries)
        {
            var full = entry.FullName;
            if (!full.StartsWith("res/", StringComparison.OrdinalIgnoreCase)) continue;
            if (full.EndsWith(".9.png", StringComparison.OrdinalIgnoreCase)) continue;

            var isPng = full.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
            var isWebp = full.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);
            if (!isPng && !isWebp) continue;

            var lower = full.ToLowerInvariant();
            var fileName = Path.GetFileNameWithoutExtension(lower);

            int nameScore = 0;
            if (fileName == "ic_launcher_round") nameScore = 100;
            else if (fileName == "ic_launcher") nameScore = 95;
            else if (fileName is "app_icon" or "ic_app" or "ic_logo" or "icon" or "ic_banner") nameScore = 80;
            else if (fileName.Contains("ic_launcher") && !fileName.Contains("foreground") && !fileName.Contains("background")) nameScore = 75;
            else if (fileName.Contains("app_icon") || fileName.Contains("logo")) nameScore = 50;
            else if (fileName.Contains("icon") && !fileName.Contains("notif") && !fileName.Contains("small") && !fileName.Contains("bg")) nameScore = 30;

            if (nameScore == 0) continue;

            int densityScore = 10;
            if (lower.Contains("xxhdpi")) densityScore = 30;
            else if (lower.Contains("xhdpi")) densityScore = 28;
            else if (lower.Contains("xxxhdpi")) densityScore = 26;
            else if (lower.Contains("hdpi")) densityScore = 22;
            else if (lower.Contains("mdpi")) densityScore = 15;
            else if (lower.Contains("ldpi")) densityScore = 5;

            int folderScore = lower.Contains("mipmap") ? 15 : 5;
            // Strongly prefer PNG since WPF BitmapImage decodes PNG natively without extra codecs
            int formatScore = isPng ? 50 : 0;

            int total = nameScore + densityScore + folderScore + formatScore;
            if (total > bestScore)
            {
                bestScore = total;
                bestEntry = entry;
            }
        }

        if (bestEntry == null || bestEntry.Length == 0 || bestEntry.Length > 2 * 1024 * 1024)
            return null;

        using var stream = bestEntry.Open();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static BitmapImage? DecodeFrozenBitmap(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = 48;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseRemoteSize(string output, out long bytes)
    {
        bytes = 0;
        var trimmed = output.Trim();
        if (long.TryParse(trimmed, out bytes)) return true;
        var m = Regex.Match(trimmed, @"\s+(\d+)\s+\d{4}-\d{2}-\d{2}");
        return m.Success && long.TryParse(m.Groups[1].Value, out bytes);
    }
}
