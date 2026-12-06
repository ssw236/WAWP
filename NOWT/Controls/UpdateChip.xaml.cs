using System.Windows;
using System.Windows.Controls;
using NOWT.Helpers;

namespace NOWT.Controls;

// The update chip in the top bar: see UpdateChip.xaml.
public partial class UpdateChip : UserControl
{
    public UpdateChip()
    {
        InitializeComponent();
    }

    private async void OnClick(object sender, RoutedEventArgs e) => await Updater.ActAsync();
}
