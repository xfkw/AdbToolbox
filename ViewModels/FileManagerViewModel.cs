using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using AdbToolbox.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace AdbToolbox.ViewModels;

public partial class FileManagerViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public ObservableCollection<RemoteFileItem> Items { get; } = new();

    [ObservableProperty]
    private string _currentPath = "/sdcard/";

    [ObservableProperty]
    private RemoteFileItem? _selectedItem;

    [ObservableProperty]
    private string _newFolderName = string.Empty;

    public FileManagerViewModel(MainViewModel main)
    {
        _main = main;
    }

    public void OnDeviceChanged(AdbDevice? device)
    {
        Items.Clear();
    }

    [RelayCommand]
    public async Task NavigateAsync(string? path)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        var target = string.IsNullOrWhiteSpace(path) ? CurrentPath : path.Trim();
        if (!target.StartsWith('/')) target = "/" + target;
        if (!target.EndsWith('/')) target += "/";

        await _main.RunBusyAsync($"正在读取目录 {target} ...", async ct =>
        {
            var list = await _main.AdbService.ListDirectoryAsync(dev.Serial, target, ct);
            CurrentPath = target;
            Items.Clear();
            foreach (var item in list)
                Items.Add(item);
            _main.SetStatus($"共 {Items.Count} 项：{CurrentPath}");
        });
    }

    [RelayCommand]
    public async Task GoUpAsync()
    {
        var p = CurrentPath.TrimEnd('/');
        if (string.IsNullOrEmpty(p) || p == "/") return;
        var idx = p.LastIndexOf('/');
        var parent = idx <= 0 ? "/" : p[..(idx + 1)];
        await NavigateAsync(parent);
    }

    [RelayCommand]
    public async Task OpenItemAsync(RemoteFileItem? item)
    {
        if (item == null) return;
        if (item.IsDirectory)
            await NavigateAsync(item.FullPath);
        else
            await DownloadItemAsync(item);
    }

    [RelayCommand]
    public async Task BrowseAndUploadAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        var dialog = new OpenFileDialog
        {
            Title = "选择要上传到设备的文件",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true || dialog.FileNames.Length == 0) return;

        await UploadFilesAsync(dialog.FileNames);
    }

    public async Task UploadFilesAsync(string[] localPaths)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;

        await _main.RunBusyAsync($"准备上传 {localPaths.Length} 个文件到 {CurrentPath}...", async ct =>
        {
            int okCount = 0;
            string lastMsg = string.Empty;
            for (int i = 0; i < localPaths.Length; i++)
            {
                _main.SetStatus($"正在上传 ({i + 1}/{localPaths.Length})：{Path.GetFileName(localPaths[i])}");
                var (ok, msg) = await _main.AdbService.PushAsync(dev.Serial, localPaths[i], CurrentPath, ct);
                if (ok) okCount++;
                lastMsg = msg;
            }
            _main.SetStatus(localPaths.Length == 1 ? lastMsg : $"上传完成：{okCount}/{localPaths.Length}");
            var list = await _main.AdbService.ListDirectoryAsync(dev.Serial, CurrentPath, ct);
            Items.Clear();
            foreach (var item in list) Items.Add(item);
        });
    }

    [RelayCommand]
    public async Task DownloadItemAsync(RemoteFileItem? item)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null || item == null) return;

        if (item.IsDirectory)
        {
            var folderDialog = new OpenFolderDialog
            {
                Title = $"选择下载目录（将保存 {item.Name}）"
            };
            if (folderDialog.ShowDialog() != true) return;
            var dest = Path.Combine(folderDialog.FolderName, item.Name);
            await _main.RunBusyAsync($"正在下载文件夹 {item.Name}...", async ct =>
            {
                var (_, msg) = await _main.AdbService.PullAsync(dev.Serial, item.FullPath, dest, ct);
                _main.SetStatus(msg);
            });
        }
        else
        {
            var saveDialog = new SaveFileDialog
            {
                Title = "下载文件到电脑",
                FileName = item.Name
            };
            if (saveDialog.ShowDialog() != true) return;
            await _main.RunBusyAsync($"正在下载 {item.Name}...", async ct =>
            {
                var (_, msg) = await _main.AdbService.PullAsync(dev.Serial, item.FullPath, saveDialog.FileName, ct);
                _main.SetStatus(msg);
            });
        }
    }

    [RelayCommand]
    public async Task DeleteItemAsync(RemoteFileItem? item)
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null || item == null) return;

        var res = MessageBox.Show(
            $"确定要删除【{item.FullPath}】吗？此操作不可恢复！",
            "确认删除",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (res != MessageBoxResult.Yes) return;

        await _main.RunBusyAsync($"正在删除 {item.Name}...", async ct =>
        {
            var (ok, msg) = await _main.AdbService.DeleteRemoteAsync(dev.Serial, item.FullPath, item.IsDirectory, ct);
            _main.SetStatus(msg);
            if (ok) Items.Remove(item);
        });
    }

    [RelayCommand]
    public async Task CreateFolderAsync()
    {
        var dev = _main.RequireOnlineDevice();
        if (dev == null) return;
        var name = NewFolderName.Trim();
        if (string.IsNullOrEmpty(name))
        {
            _main.SetStatus("请输入新文件夹名称");
            return;
        }

        var full = $"{CurrentPath}{name}";
        await _main.RunBusyAsync($"正在创建目录 {name}...", async ct =>
        {
            var (ok, msg) = await _main.AdbService.MakeDirectoryAsync(dev.Serial, full, ct);
            _main.SetStatus(msg);
            if (ok)
            {
                NewFolderName = string.Empty;
                var list = await _main.AdbService.ListDirectoryAsync(dev.Serial, CurrentPath, ct);
                Items.Clear();
                foreach (var item in list) Items.Add(item);
            }
        });
    }
}
