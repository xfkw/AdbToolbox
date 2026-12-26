namespace AdbToolbox.Models;

public class AppConfig
{
    public string AdbPath { get; set; } = string.Empty;
    public string ScrcpyPath { get; set; } = string.Empty;
    public int ScanPort { get; set; } = 5555;
    public bool CleanupChildrenOnExit { get; set; } = true;
    public bool InstallReplace { get; set; } = true;
    public bool InstallDowngrade { get; set; } = true;
    public bool InstallGrantPermissions { get; set; } = true;
    public string ThemeMode { get; set; } = "Dark";
    public List<SavedDevice> SavedDevices { get; set; } = new();
    public List<CommandSnippet> Snippets { get; set; } = new();
}
