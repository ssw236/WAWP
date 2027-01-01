using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using WAWP.Objects;

namespace WAWP.Controls;

// A player's last 5 matches in detail, opened by clicking them: see RecentMatchesPanel.xaml.
public partial class RecentMatchesPanel : UserControl
{
    public RecentMatchesPanel(Player player)
    {
        Player = player;
        // Their name, or their agent if they hide it.
        Title = player?.IgnData is { Hidden: false } name ? name.PlainName : player?.IdentityData?.Name ?? "Name hidden";
        InitializeComponent();
    }

    public Player Player { get; }
    public string Title { get; }

    private void OpenBoard(object sender, RoutedEventArgs e) => SavedScoreboard.Open(sender);

    // Closes the popup it's in, as the skins' close button does.
    private void CloseClick(object sender, RoutedEventArgs e) =>
        RaiseEvent(new RoutedEventArgs(InventoryControl.CloseButtonEvent));

    // Whether a click landed on a link (a player's name), which opens their profile instead.
    public static bool OnLink(object source)
    {
        for (var at = source as DependencyObject; at is not null; )
        {
            if (at is Hyperlink or ButtonBase)
                return true;
            at = at is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(at) ?? LogicalTreeHelper.GetParent(at)
                : LogicalTreeHelper.GetParent(at);
        }
        return false;
    }
}
