using System.Windows.Controls;
using System.Windows.Input;
using AdbToolbox.Models;
using AdbToolbox.ViewModels;

namespace AdbToolbox.Views;

public partial class FileManagerView : UserControl
{
    public FileManagerView()
    {
        InitializeComponent();
    }

    private async void FilesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is FileManagerViewModel vm && vm.SelectedItem is RemoteFileItem item)
        {
            await vm.OpenItemAsync(item);
        }
    }
}
