using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using WAWP.Helpers;

namespace WAWP.Controls;

public partial class SavedScoreboard : UserControl
{
    public SavedScoreboard() => InitializeComponent();

    private void OpenProfile(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SavedPlayer { Tracker: { } profile } }) return;
        try
        {
            Process.Start(new ProcessStartInfo(profile.AbsoluteUri) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            MessageBox.Show("Windows couldn't open your browser.", "WAWP");
        }
    }
}
