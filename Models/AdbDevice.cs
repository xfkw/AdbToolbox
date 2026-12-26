using CommunityToolkit.Mvvm.ComponentModel;

namespace AdbToolbox.Models;

public partial class AdbDevice : ObservableObject
{
    public string Serial { get; init; } = string.Empty;

    [ObservableProperty]
    private string _state = string.Empty;

    [ObservableProperty]
    private string _model = string.Empty;

    [ObservableProperty]
    private string _product = string.Empty;

    [ObservableProperty]
    private string _alias = string.Empty;

    [ObservableProperty]
    private string _androidVersion = string.Empty;

    [ObservableProperty]
    private int _sdkInt;

    [ObservableProperty]
    private int _batteryLevel = -1;

    [ObservableProperty]
    private string _ipAddress = string.Empty;

    [ObservableProperty]
    private string _resolution = string.Empty;

    [ObservableProperty]
    private bool _isRooted;

    [ObservableProperty]
    private string _deviceCategory = "设备";

    [ObservableProperty]
    private string _categoryIcon = "📱";

    [ObservableProperty]
    private int _dpi;

    public bool IsWireless => Serial.Contains(':');

    public bool IsOnline => string.Equals(State, "device", StringComparison.OrdinalIgnoreCase);

    public string StateText => State switch
    {
        "device" => "已连接",
        "unauthorized" => "未授权",
        "offline" => "离线",
        _ => State
    };

    public string DisplayName
    {
        get
        {
            var title = !string.IsNullOrWhiteSpace(Alias)
                ? Alias
                : !string.IsNullOrWhiteSpace(Model)
                    ? Model
                    : Serial;
            var mode = IsWireless ? "WiFi" : "USB";
            return IsOnline ? $"{CategoryIcon} {title} [{mode}]" : $"{CategoryIcon} {title} [{StateText}]";
        }
    }

    partial void OnAliasChanged(string value) => OnPropertyChanged(nameof(DisplayName));
    partial void OnModelChanged(string value) => OnPropertyChanged(nameof(DisplayName));
    partial void OnCategoryIconChanged(string value) => OnPropertyChanged(nameof(DisplayName));
    partial void OnStateChanged(string value)
    {
        OnPropertyChanged(nameof(IsOnline));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(DisplayName));
    }
}
