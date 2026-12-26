namespace AdbToolbox.Models;

public class SavedDevice
{
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string DeviceType { get; set; } = "TV/盒子";
    public DateTime LastConnected { get; set; } = DateTime.Now;

    public string DisplayLabel => string.IsNullOrWhiteSpace(Name)
        ? Address
        : $"{Name} ({Address})";
}
