using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WAWP.Helpers;
using WAWP.Objects;

namespace WAWP.Controls;

// A team's players as a table: see TeamBoard.xaml.
public partial class TeamBoard : UserControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(TeamBoard),
        new PropertyMetadata("")
    );

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent),
        typeof(Brush),
        typeof(TeamBoard),
        new PropertyMetadata(Brushes.Transparent)
    );

    public static readonly DependencyProperty AverageProperty = DependencyProperty.Register(
        nameof(Average),
        typeof(TeamAverage),
        typeof(TeamBoard),
        new PropertyMetadata(null)
    );

    public static readonly DependencyProperty PlayersProperty = DependencyProperty.Register(
        nameof(Players),
        typeof(IList<Player>),
        typeof(TeamBoard),
        new PropertyMetadata(null)
    );

    public TeamBoard()
    {
        InitializeComponent();
    }

    // e.g. "Your team".
    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    // The colour of the mark before the title: teal for your side, red for the other.
    public Brush Accent
    {
        get => (Brush)GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    // The team's average rank, or null when it isn't known.
    public TeamAverage Average
    {
        get => (TeamAverage)GetValue(AverageProperty);
        set => SetValue(AverageProperty, value);
    }

    public IList<Player> Players
    {
        get => (IList<Player>)GetValue(PlayersProperty);
        set => SetValue(PlayersProperty, value);
    }
}
