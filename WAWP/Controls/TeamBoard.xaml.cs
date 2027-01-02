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

// One side of the face-off: see TeamBoard.xaml.
public partial class TeamBoard : UserControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(TeamBoard),
        new PropertyMetadata("")
    );

    public static readonly DependencyProperty MirroredProperty = DependencyProperty.Register(
        nameof(Mirrored), typeof(bool), typeof(TeamBoard), new PropertyMetadata(false));

    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(TeamBoard),
        new PropertyMetadata(1, (d, _) => d.CoerceValue(RowMarginProperty)));

    public static readonly DependencyProperty RowMarginProperty = DependencyProperty.Register(
        nameof(RowMargin), typeof(Thickness), typeof(TeamBoard),
        new PropertyMetadata(new Thickness(0, 0, 0, 6), null,
            (d, _) => new Thickness(0, 0, ((TeamBoard)d).Columns > 1 ? 10 : 0, 6)));

    // The other team's side, facing yours.
    public bool Mirrored
    {
        get => (bool)GetValue(MirroredProperty);
        set => SetValue(MirroredProperty, value);
    }

    // How many players sit side by side: two when everyone is in one list, as in Deathmatch.
    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public Thickness RowMargin => (Thickness)GetValue(RowMarginProperty);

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

    // The colour of the title: cyan for your side, red for the other.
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
