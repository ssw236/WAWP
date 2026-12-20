using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Navigation;
using WAWP.Objects;

namespace WAWP.Controls;

// One teammate in agent select, as a wide row down the left: see PickRow.xaml.
public partial class PickRow : UserControl
{
    public static readonly DependencyProperty PlayerProperty = DependencyProperty.Register(
        nameof(Player),
        typeof(Player),
        typeof(PickRow),
        new PropertyMetadata(null)
    );

    public PickRow()
    {
        InitializeComponent();
        AddHandler(InventoryControl.CloseButtonEvent, new RoutedEventHandler((_, e) =>
        {
            popup.IsOpen = false;
            e.Handled = true;
        }));
    }

    private void PickChanged(object sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (e.Property != TagProperty || !Agent.IsLoaded || !SystemParameters.ClientAreaAnimation)
            return;
        var scale = new System.Windows.Media.ScaleTransform();
        Agent.RenderTransform = scale;
        var ease = new System.Windows.Media.Animation.QuadraticEase();
        var duration = new Duration(System.TimeSpan.FromMilliseconds(240));
        var zoom = new System.Windows.Media.Animation.DoubleAnimation(0.86, 1, duration) { EasingFunction = ease };
        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, zoom);
        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, zoom);
        Agent.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.45, 1, duration));
    }

    public Player Player
    {
        get => (Player)GetValue(PlayerProperty);
        set => SetValue(PlayerProperty, value);
    }

    // A click on the row opens their last 5 matches in detail; their name opens their profile.
    private void RowClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || Player?.PlayerUiData is null || RecentMatchesPanel.OnLink(e.OriginalSource))
            return;
        popup.Child = new RecentMatchesPanel(Player);
        popup.IsOpen = true;
        e.Handled = true;
    }

    private void HandleLinkClick(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(((Hyperlink)sender).NavigateUri.ToString()) { UseShellExecute = true });
        e.Handled = true;
    }
}
