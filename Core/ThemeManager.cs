using System.Windows;
using Microsoft.Win32;

namespace AdbToolbox.Core;

public static class ThemeManager
{
    private const string DarkUri = "pack://application:,,,/Styles/ThemeDark.xaml";
    private const string LightUri = "pack://application:,,,/Styles/ThemeLight.xaml";

    public static bool IsDarkActive { get; private set; } = true;

    public static void ApplyTheme(string mode)
    {
        var app = Application.Current;
        if (app == null) return;

        bool useDark = mode switch
        {
            "Light" => false,
            "Auto" => IsSystemDarkMode(),
            _ => true
        };

        var targetUri = new Uri(useDark ? DarkUri : LightUri, UriKind.Absolute);
        var dicts = app.Resources.MergedDictionaries;
        if (dicts.Count > 0)
        {
            dicts[0] = new ResourceDictionary { Source = targetUri };
        }
        else
        {
            dicts.Add(new ResourceDictionary { Source = targetUri });
        }

        IsDarkActive = useDark;
    }

    public static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int intVal)
                return intVal == 0;
        }
        catch
        {
            // Fallback to dark mode if registry key is unavailable
        }
        return true;
    }
}
