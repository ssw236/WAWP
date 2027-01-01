using System.Windows;
using System.Windows.Controls;
using WAWP.Controls;
using WAWP.Objects;
using System.Diagnostics;

namespace WAWP.Views;

public partial class Home : UserControl
{
    public Home()
    {
        InitializeComponent();
        CustomPopup.AddHandler(InventoryControl.CloseButtonEvent, new RoutedEventHandler((_, e) =>
        {
            CustomPopup.IsOpen = false;
            e.Handled = true;
        }));
    }

    private void OpenCustomPlayer(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Player player } || RecentMatchesPanel.OnLink(e.OriginalSource)) return;
        CustomPopup.Child = new RecentMatchesPanel(player);
        CustomPopup.IsOpen = true;
        e.Handled = true;
    }

    private void CustomProfile(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.ToString()) { UseShellExecute = true });
        e.Handled = true;
    }

}
