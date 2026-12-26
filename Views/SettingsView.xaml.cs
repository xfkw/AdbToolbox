using System.Windows.Controls;
using System.Windows.Input;
using AdbToolbox.Core;

namespace AdbToolbox.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    private void RepoLink_Click(object sender, MouseButtonEventArgs e)
    {
        UpdateService.OpenUrl(UpdateService.RepoUrl);
    }
}
