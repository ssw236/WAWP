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

    public static readonly DependencyProperty MirroredProperty = DependencyProperty.Register(
        nameof(Mirrored),
        typeof(bool),
        typeof(PlayerControl),
        new PropertyMetadata(false)
    );

    // On the other team's side, facing yours.
    public bool Mirrored
    {
        get => (bool)GetValue(MirroredProperty);
        set => SetValue(MirroredProperty, value);
    }

    public static readonly DependencyProperty TallProperty = DependencyProperty.Register(
        nameof(Tall),
        typeof(bool),
        typeof(PlayerControl),
        new PropertyMetadata(false)
    );

    // The row has room for another line: see BoardFit.
    public bool Tall
    {
        get => (bool)GetValue(TallProperty);
        private set => SetValue(TallProperty, value);
    }

    public PlayerControl()
    {
        InitializeComponent();
        Row.SizeChanged += (_, e) => Tall = e.NewSize.Height >= 120;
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

    // A click anywhere else on the row opens more about them under it, or closes it again. The
    // name opens their profile instead, and their skins open from the strip.
    private void RowClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || PlayerCell?.PlayerUiData is null || RecentMatchesPanel.OnLink(e.OriginalSource))
            return;
        Expanded = !Expanded;
        e.Handled = true;
    }

    public PlayerDetails DetailsPanel { get; private set; }

    internal void ReleaseDetails()
    {
        if (DetailsPanel != null) DetailsPanel.SkinsClicked -= ButtonUpHandler;
        DetailsPanel = null;
        OpenEdge.Visibility = Visibility.Collapsed;
    }

    public bool Expanded
    {
        get => DetailsPanel?.Parent != null;
        set
        {
            if (value == Expanded) return;
            DependencyObject host = this;
            while (host != null && host is not Views.Match)
                host = System.Windows.Media.VisualTreeHelper.GetParent(host);
            if (host is not Views.Match match) return;
            if (value)
            {
                DetailsPanel = new PlayerDetails { Player = PlayerCell };
                DetailsPanel.SkinsClicked += ButtonUpHandler;
                match.ShowDetails(this, DetailsPanel);
                OpenEdge.Visibility = Visibility.Visible;
                DetailsPanel.Focusable = true;
                DetailsPanel.Focus();
            }
            else match.CloseDetails();
        }
    }

    private void ClosePopupEventHandlerMethod(object sender, RoutedEventArgs e)
    {
        popup.IsOpen = false;
        e.Handled = true;
    }
}
