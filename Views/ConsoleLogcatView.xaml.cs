using System.Windows.Controls;
using System.Windows.Input;
using AdbToolbox.ViewModels;

namespace AdbToolbox.Views;

public partial class ConsoleLogcatView : UserControl
{
    public ConsoleLogcatView()
    {
        InitializeComponent();
    }

    private async void CommandInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not ConsoleLogcatViewModel vm) return;
        if (e.Key == Key.Enter)
        {
            await vm.ExecuteCommandAsync();
        }
        else if (e.Key == Key.Up)
        {
            vm.NavigateHistoryUp();
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            vm.NavigateHistoryDown();
            e.Handled = true;
        }
    }
}
