using System.IO;

namespace AdbToolbox.Core;

public static class ToolLocator
{
    public static string? FindAdb(string? configuredPath = null)
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var candidates = new List<string?>
        {
            Path.Combine(baseDir, "tools", "adb.exe"),
            Path.Combine(baseDir, "tools", "platform-tools", "adb.exe"),
            Path.Combine(baseDir, "adb.exe"),
            configuredPath
        };

        foreach (var c in candidates)
        {
            if (!string.IsNullOrWhiteSpace(c) && File.Exists(c))
                return Path.GetFullPath(c);
        }

        var fromPath = FindInPath("adb.exe");
        if (fromPath != null) return fromPath;

        var commonLocations = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "adb.exe"),
            @"C:\Android\Sdk\platform-tools\adb.exe",
            @"C:\platform-tools\adb.exe",
            @"D:\Android\Sdk\platform-tools\adb.exe",
            @"D:\dsh\_env\tools\Android\Sdk\platform-tools\adb.exe"
        };

        foreach (var loc in commonLocations)
        {
            if (File.Exists(loc))
                return Path.GetFullPath(loc);
        }

        return null;
    }

    public static string? FindScrcpy(string? configuredPath = null)
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var candidates = new List<string?>
        {
            Path.Combine(baseDir, "tools", "scrcpy", "scrcpy.exe"),
            Path.Combine(baseDir, "tools", "scrcpy.exe"),
            Path.Combine(baseDir, "scrcpy.exe"),
            configuredPath
        };

        foreach (var c in candidates)
        {
            if (!string.IsNullOrWhiteSpace(c) && File.Exists(c))
                return Path.GetFullPath(c);
        }

        var fromPath = FindInPath("scrcpy.exe");
        if (fromPath != null) return fromPath;

        var commonLocations = new[]
        {
            @"C:\scrcpy\scrcpy.exe",
            @"D:\scrcpy\scrcpy.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", "scrcpy.exe")
        };

        foreach (var loc in commonLocations)
        {
            if (File.Exists(loc))
                return Path.GetFullPath(loc);
        }

        // Check WinGet Packages directory (e.g., Genymobile.scrcpy_*\scrcpy-win64-*\scrcpy.exe)
        try
        {
            var pkgRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(pkgRoot))
            {
                var hit = Directory.EnumerateFiles(pkgRoot, "scrcpy.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (hit != null) return Path.GetFullPath(hit);
            }
        }
        catch
        {
            // Ignore directory enumeration errors
        }

        return null;
    }

    private static string? FindInPath(string exeName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv)) return null;

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var full = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(full))
                    return Path.GetFullPath(full);
            }
            catch
            {
                // Ignore invalid PATH entries
            }
        }

        return null;
    }
}
