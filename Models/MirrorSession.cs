using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AdbToolbox.Models;

public partial class MirrorSession : ObservableObject
{
    public string SessionId { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string DeviceSerial { get; init; } = string.Empty;
    public string DeviceName { get; init; } = string.Empty;
    public int ProcessId { get; init; }
    public string Summary { get; init; } = string.Empty;
    public string ModeText { get; init; } = "窗口";
    public bool IsRecording { get; init; }
    public string? RecordPath { get; init; }
    public string StartedAtText { get; init; } = DateTime.Now.ToString("HH:mm:ss");
    internal Process? Process { get; init; }

    public string RecordBadge => IsRecording ? "⏺ 录制中" : string.Empty;
}
