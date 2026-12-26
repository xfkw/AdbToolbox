using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AdbToolbox.Models;

public partial class AppInfo : ObservableObject
{
    private static readonly string[] Palette =
    {
        "#0A84FF", "#30D158", "#FF9F0A", "#BF5AF2", "#FF375F", "#5E5CE6", "#64D2FF", "#FF6961"
    };

    public string PackageName { get; set; } = string.Empty;
    public string ApkPath { get; set; } = string.Empty;
    public bool IsSystem { get; set; }
    public bool IsDisabled { get; set; }
    public bool IsThirdParty => !IsSystem;

    [ObservableProperty]
    private ImageSource? _iconImage;

    public bool HasIcon => IconImage != null;

    public string TypeText => IsSystem ? "系统" : "用户";
    public string StatusText => IsDisabled ? "已停用" : "正常";

    public string Monogram
    {
        get
        {
            var last = PackageName.Split('.').LastOrDefault(s => !string.IsNullOrEmpty(s)) ?? "A";
            return char.ToUpperInvariant(last[0]).ToString();
        }
    }

    public string MonogramColor
    {
        get
        {
            if (string.IsNullOrEmpty(PackageName)) return Palette[0];
            int hash = 0;
            foreach (var c in PackageName) hash = (hash * 31 + c) & 0x7FFFFFFF;
            return Palette[hash % Palette.Length];
        }
    }

    partial void OnIconImageChanged(ImageSource? value) => OnPropertyChanged(nameof(HasIcon));
}
