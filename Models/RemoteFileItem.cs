namespace AdbToolbox.Models;

public class RemoteFileItem
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }
    public string SizeText { get; set; } = string.Empty;
    public string Permissions { get; set; } = string.Empty;
    public string ModifiedTime { get; set; } = string.Empty;
    public string Icon => IsDirectory ? "📁" : "📄";
}
