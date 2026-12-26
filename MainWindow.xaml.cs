using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AdbToolbox.Core;
using AdbToolbox.ViewModels;

namespace AdbToolbox;

public partial class MainWindow : Window
{
    private const int GWL_STYLE = -16;
    private const int WS_SYSMENU = 0x00080000;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new MainViewModel();
        DataContext = _vm;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        // Strip WS_SYSMENU so Windows never paints native min/max/close caption buttons
        var style = GetWindowLong(hwnd, GWL_STYLE);
        SetWindowLong(hwnd, GWL_STYLE, style & ~WS_SYSMENU);

        // Request native rounded corners on Windows 11
        try
        {
            int pref = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch
        {
            // Ignore on older Windows versions that do not support DWMWA_WINDOW_CORNER_PREFERENCE
        }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await _vm.InitializeAsync();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _vm.StopTelemetryLoop();
        _vm.ConsoleVm.StopLogcat();
        if (_vm.ConfigService.Config.CleanupChildrenOnExit)
        {
            ProcessRunner.CleanupTrackedProcesses();
        }
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        _vm.SetWindowMinimized(WindowState == WindowState.Minimized);
        var isMax = WindowState == WindowState.Maximized;
        RootBorder.Margin = isMax ? new Thickness(7) : new Thickness(0);
        MaxIcon.Data = Geometry.Parse(isMax
            ? "M 2.5,0.5 L 10.5,0.5 L 10.5,8.5 M 0.5,2.5 L 8.5,2.5 L 8.5,10.5 L 0.5,10.5 Z"
            : "M 0.5,0.5 L 10.5,0.5 L 10.5,10.5 L 0.5,10.5 Z");
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaxBtn_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tagStr } || !int.TryParse(tagStr, out var idx))
            return;

        _vm.SelectedTabIndex = idx;
        ViewQuick.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        ViewScreen.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        ViewApps.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
        ViewFiles.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
        ViewConsole.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;
        ViewSettings.Visibility = idx == 5 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            await _vm.HandleDroppedFilesAsync(files);
        }
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_vm.QuickVm.IsKeyboardCaptureEnabled) return;
        if (_vm.SelectedTabIndex != 0) return;

        // Avoid intercepting typing inside TextBox
        if (Keyboard.FocusedElement is TextBox) return;

        int? keyCode = e.Key switch
        {
            Key.Up => 19,
            Key.Down => 20,
            Key.Left => 21,
            Key.Right => 22,
            Key.Enter => 23,
            Key.Escape => 4,
            Key.Back => 4,
            Key.Home => 3,
            Key.Space => 85,
            Key.VolumeUp => 24,
            Key.VolumeDown => 25,
            Key.VolumeMute => 164,
            _ => null
        };

        if (keyCode.HasValue)
        {
            e.Handled = true;
            await _vm.QuickVm.SendKeyAsync(keyCode.Value.ToString());
        }
    }
}
