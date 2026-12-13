using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Navigation;
using WAWP.Objects;

namespace WAWP.Controls;

public partial class PlayerControl : UserControl
{
    public static readonly DependencyProperty PlayerProperty = DependencyProperty.Register(
        "PlayerCell",
        typeof(Player),
        typeof(PlayerControl),
        new PropertyMetadata(new Player())
    );

    public PlayerControl()
    {
        InitializeComponent();
        AddHandler(
            InventoryControl.CloseButtonEvent,
            new RoutedEventHandler(ClosePopupEventHandlerMethod)
        );
    }

    public Player PlayerCell
    {
        get => (Player)GetValue(PlayerProperty);
        set => SetValue(PlayerProperty, value);
    }

    private void HandleLinkClick(object sender, RequestNavigateEventArgs e)
    {
        var hl = (Hyperlink)sender;
        var navigateUri = hl.NavigateUri.ToString();
        Process.Start(new ProcessStartInfo(navigateUri) { UseShellExecute = true });
        e.Handled = true;
    }

    // Opens the player's skins, titled with their name, or their agent if they hide it.
    private void ButtonUpHandler(object sender, MouseButtonEventArgs e)
    {
        var player = PlayerCell;
        if (player?.SkinData is null)
            return;
        var title = player.IgnData is { Hidden: false } name ? name.PlainName : player.IdentityData?.Name ?? "Name hidden";
        popup.Child = new InventoryControl(player.SkinData, title);
        popup.IsOpen = true;
        e.Handled = true;
    }

    // A click anywhere else on the row opens their last 5 matches in detail. The name opens their
    // profile and the skins their skins instead.
    private void RowClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || PlayerCell?.PlayerUiData is null || RecentMatchesPanel.OnLink(e.OriginalSource))
            return;
        popup.Child = new RecentMatchesPanel(PlayerCell);
        popup.IsOpen = true;
        e.Handled = true;
    }

    private void ClosePopupEventHandlerMethod(object sender, RoutedEventArgs e)
    {
        popup.IsOpen = false;
        e.Handled = true;
    }
}
