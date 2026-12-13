using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Navigation;
using WAWP.Objects;

namespace WAWP.Controls;

// A party member as a tall card in the lobby: see PartyCard.xaml.
public partial class PartyCard : UserControl
{
    public static readonly DependencyProperty PlayerProperty = DependencyProperty.Register(
        nameof(Player),
        typeof(Player),
        typeof(PartyCard),
        new PropertyMetadata(null)
    );

    public PartyCard()
    {
        InitializeComponent();
        AddHandler(InventoryControl.CloseButtonEvent, new RoutedEventHandler((_, e) =>
        {
            popup.IsOpen = false;
            e.Handled = true;
        }));
    }

    // A click on the card opens their last 5 matches in detail; their name opens their profile.
    private void CardClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.Handled || Player?.PlayerUiData is null || RecentMatchesPanel.OnLink(e.OriginalSource))
            return;
        popup.Child = new RecentMatchesPanel(Player);
        popup.IsOpen = true;
        e.Handled = true;
    }

    public Player Player
    {
        get => (Player)GetValue(PlayerProperty);
        set => SetValue(PlayerProperty, value);
    }

    private void HandleLinkClick(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(((Hyperlink)sender).NavigateUri.ToString()) { UseShellExecute = true });
        e.Handled = true;
    }
}
