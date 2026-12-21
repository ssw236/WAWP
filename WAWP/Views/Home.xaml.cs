using System.Windows;
using System.Windows.Controls;
using WAWP.ViewModels;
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
        DataContextChanged += DataContextChangedHandler;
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

    private void DataContextChangedHandler(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not HomeViewModel viewModel)
            return;
        viewModel.GoMatchEvent += () =>
        {
            Dispatcher.Invoke(() =>
            {
                if (GoMatch.Command.CanExecute(null))
                    GoMatch.Command.Execute(null);
            });
        };
    }
}
