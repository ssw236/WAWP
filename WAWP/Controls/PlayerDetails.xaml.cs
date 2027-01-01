using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WAWP.Objects;

namespace WAWP.Controls;

// The strip that opens under a player's row when it's clicked: see PlayerDetails.xaml.
public partial class PlayerDetails : UserControl
{
    private void OpenBoard(object sender, RoutedEventArgs e) => SavedScoreboard.Open(sender);

    public static readonly DependencyProperty PlayerProperty = DependencyProperty.Register(
        nameof(Player),
        typeof(Player),
        typeof(PlayerDetails),
        new PropertyMetadata(null, (d, _) => ((PlayerDetails)d).Refresh())
    );

    private static readonly DependencyPropertyKey RrTotalKey = DependencyProperty.RegisterReadOnly(
        nameof(RrTotal), typeof(string), typeof(PlayerDetails), new PropertyMetadata(null));

    private static readonly DependencyPropertyKey RrColourKey = DependencyProperty.RegisterReadOnly(
        nameof(RrColour), typeof(string), typeof(PlayerDetails), new PropertyMetadata("#E8EAF0"));

    private static readonly DependencyPropertyKey MostPlayedKey = DependencyProperty.RegisterReadOnly(
        nameof(MostPlayed), typeof(List<AgentCount>), typeof(PlayerDetails), new PropertyMetadata(null));

    // Raised when their skins are clicked, to open all of them.
    public event MouseButtonEventHandler SkinsClicked;

    private void SkinsUp(object sender, MouseButtonEventArgs e) => SkinsClicked?.Invoke(this, e);

    public PlayerDetails()
    {
        InitializeComponent();
    }

    public Player Player
    {
        get => (Player)GetValue(PlayerProperty);
        set => SetValue(PlayerProperty, value);
    }

    // The RR their last 5 gave in all, e.g. "+21 RR"; null when none of them gave RR (unranked
    // modes, or not loaded yet).
    public string RrTotal => (string)GetValue(RrTotalKey.DependencyProperty);

    // Green when they gained RR overall, red when they lost it.
    public string RrColour => (string)GetValue(RrColourKey.DependencyProperty);

    // The agents they played in their last 5, most played first.
    public List<AgentCount> MostPlayed => (List<AgentCount>)GetValue(MostPlayedKey.DependencyProperty);

    // Works the totals out again from their matches: called when it opens, as the RR of each match
    // can arrive after the row first shows.
    public void Refresh()
    {
        var matches = Player?.RecentStats?.Matches ?? new List<RecentMatch>();
        var gains = matches
            .Select(m => int.TryParse(m.Rr, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var rr) ? rr : (int?)null)
            .Where(rr => rr is not null)
            .Select(rr => rr.Value)
            .ToList();
        var total = gains.Sum();
        SetValue(RrTotalKey, gains.Count == 0 ? null : $"{(total > 0 ? "+" : "")}{total} RR");
        SetValue(RrColourKey, total > 0 ? "#2FD0A0" : total < 0 ? "#F2545B" : "#E8EAF0");
        SetValue(
            MostPlayedKey,
            matches
                .Where(m => !string.IsNullOrEmpty(m.AgentName))
                .GroupBy(m => m.AgentName)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => matches.IndexOf(g.First()))
                .Select(g => new AgentCount(g.First().AgentImage, g.Key, $"×{g.Count()}"))
                .ToList()
        );
    }
}

// An agent they played, and how many of their last 5 they played it in, e.g. "×3".
public sealed record AgentCount(ImageSource Image, string Name, string Times);
