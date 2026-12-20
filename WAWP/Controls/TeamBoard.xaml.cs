using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

    public static readonly DependencyProperty RoundsProperty = DependencyProperty.Register(
        nameof(Rounds), typeof(int?), typeof(TeamBoard), new PropertyMetadata(null));

    public int? Rounds
    {
        get => (int?)GetValue(RoundsProperty);
        set => SetValue(RoundsProperty, value);
    }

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
        new PropertyMetadata(null, (d, e) => ((TeamBoard)d).FadeIfNew(e.OldValue as IList<Player>, e.NewValue as IList<Player>))
    );

    // Different players fade in, so a new match or party doesn't just jump in. The same players
    // loaded again (the lobby is looked up every so often) stay as they are.
    private void FadeIfNew(IList<Player> before, IList<Player> now)
    {
        static HashSet<Guid> Who(IList<Player> players) =>
            players?.Where(p => p?.PlayerUiData is not null).Select(p => p.PlayerUiData.Puuid).ToHashSet() ?? new();
        if (now is not { Count: > 0 } || Who(before).SetEquals(Who(now)) || Rows is null || !IsLoaded)
            return;
        Rows.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuadraticEase() }
        );
    }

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
