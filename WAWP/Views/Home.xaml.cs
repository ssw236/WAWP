using System.Windows;
using System.Windows.Controls;
using WAWP.ViewModels;

namespace WAWP.Views;

public partial class Home : UserControl
{
    public Home()
    {
        InitializeComponent();
        DataContextChanged += DataContextChangedHandler;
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
