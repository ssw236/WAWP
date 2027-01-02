using System;
using System.Collections.Generic;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WAWP.Objects;

[INotifyPropertyChanged]
public partial class IgnData
{
    [ObservableProperty]
    private Visibility _trackerDisabled;

    [ObservableProperty]
    private Visibility _trackerEnabled;

    [ObservableProperty]
    private Uri _trackerUri;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlainName))]
    [NotifyPropertyChangedFor(nameof(NamePart))]
    [NotifyPropertyChangedFor(nameof(TagPart))]
    [NotifyPropertyChangedFor(nameof(Hidden))]
    private string _username;

    // The name without the tracker.gg link marker, for places that can't be clicked.
    public string PlainName => Username?.Replace(" 🔗", "");

    // "Name" and "#TAG", shown apart so the tag can be quieter than the name.
    public string NamePart => TagAt > 0 ? PlainName[..TagAt] : PlainName;
    public string TagPart => TagAt > 0 ? PlainName[TagAt..] : "";

    // They hide their name, and Riot doesn't allow showing it.
    public bool Hidden => PlainName is null or "" or "----";

    private int TagAt => PlainName?.LastIndexOf('#') ?? -1;
}

[INotifyPropertyChanged]
public partial class IdentityData
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Portrait))]
    private Uri _image;

    public object Portrait => Helpers.RecentMatches.Portrait(Image);

    [ObservableProperty]
    private string _name;

    // In the lobby: their player card's tall art, and the title they show under their name.
    [ObservableProperty]
    private Uri _art;

    [ObservableProperty]
    private string _title;
}

[INotifyPropertyChanged]
public partial class PlayerUIData
{
    [ObservableProperty]
    private string _partyColour;

    // "Duo", "Trio", "4-stack" or "5-stack" when they queued with others in this match; else null.
    [ObservableProperty]
    private string _partyLabel;

    // This row is you: marked "You" after the name.
    [ObservableProperty]
    private bool _isYou;

    [ObservableProperty]
    private Guid _partyUuid;

    [ObservableProperty]
    private Guid _Puuid;
}

[INotifyPropertyChanged]
public partial class SeasonData
{
    [ObservableProperty]
    private Guid _currentSeason;

    [ObservableProperty]
    private Guid _previouspreviouspreviousSeason;

    [ObservableProperty]
    private Guid _previouspreviousSeason;

    [ObservableProperty]
    private Guid _previousSeason;
}

[INotifyPropertyChanged]
public partial class SkinData
{
    // How many of their weapons have a paid skin on (not the default); null when unknown.
    public int? PaidSkins { get; init; }

    [ObservableProperty]
    private Uri _banditImage;

    [ObservableProperty]
    private string _banditName;

    [ObservableProperty]
    private Uri _wardenImage;

    [ObservableProperty]
    private string _wardenName;

    [ObservableProperty]
    private Uri _aresImage;

    [ObservableProperty]
    private string _aresName;

    [ObservableProperty]
    private Uri _buckyImage;

    [ObservableProperty]
    private string _buckyName;

    [ObservableProperty]
    private Uri _bulldogImage;

    [ObservableProperty]
    private string _bulldogName;

    [ObservableProperty]
    private Uri _cardImage;

    [ObservableProperty]
    private string _cardName;

    [ObservableProperty]
    private Uri _classicImage;

    [ObservableProperty]
    private string _classicName;

    [ObservableProperty]
    private Uri _frenzyImage;

    [ObservableProperty]
    private string _frenzyName;

    [ObservableProperty]
    private Uri _ghostImage;

    [ObservableProperty]
    private string _ghostName;

    [ObservableProperty]
    private Uri _guardianImage;

    [ObservableProperty]
    private string _guardianName;

    [ObservableProperty]
    private Uri _judgeImage;

    [ObservableProperty]
    private string _judgeName;

    [ObservableProperty]
    private Uri _largeCardImage;

    [ObservableProperty]
    private Uri _marshalImage;

    [ObservableProperty]
    private string _marshalName;

    [ObservableProperty]
    private Uri _outlawImage;

    [ObservableProperty]
    private string _outlawName;

    [ObservableProperty]
    private Uri _meleeImage;

    [ObservableProperty]
    private string _meleeName;

    [ObservableProperty]
    private Uri _odinImage;

    [ObservableProperty]
    private string _odinName;

    [ObservableProperty]
    private Uri _operatorImage;

    [ObservableProperty]
    private string _operatorName;

    [ObservableProperty]
    private Uri _phantomImage;

    [ObservableProperty]
    private string _phantomName;

    [ObservableProperty]
    private Uri _sheriffImage;

    [ObservableProperty]
    private string _sheriffName;

    [ObservableProperty]
    private Uri _shortyImage;

    [ObservableProperty]
    private string _shortyName;

    [ObservableProperty]
    private Uri _spectreImage;

    [ObservableProperty]
    private string _spectreName;

    [ObservableProperty]
    private Uri _spray1Image;

    [ObservableProperty]
    private string _spray1Name;

    [ObservableProperty]
    private Uri _spray2Image;

    [ObservableProperty]
    private string _spray2Name;

    [ObservableProperty]
    private Uri _spray3Image;

    [ObservableProperty]
    private string _spray3Name;

    [ObservableProperty]
    private Uri _spray4Image;

    [ObservableProperty]
    private string _spray4Name;

    [ObservableProperty]
    private Uri _stingerImage;

    [ObservableProperty]
    private string _stingerName;

    [ObservableProperty]
    private Uri _vandalImage;

    [ObservableProperty]
    private string _vandalName;
}

[INotifyPropertyChanged]
public partial class RankData
{
    public Guid CompetitiveSeason { get; set; }
    // RR in the current act, for the bar under the rank.
    public int Rr { get; set; }

    // Riot refused to send it while limiting requests: it is asked for again after.
    public bool Refused { get; set; }

    [ObservableProperty]
    private int _maxRr = 100;

    [ObservableProperty]
    private Uri[] _rankImages;

    [ObservableProperty]
    private string[] _rankNames;

    // The rest is set before the player's card is shown.

    // The tiers RankImages shows: the current act's, then the three before it; 0 is unranked.
    public int[] Tiers { get; set; } = new int[4];

    // The highest rank they have won a game at, in any act; 0 if none.
    public int PeakTier { get; set; }
    public Uri PeakImage { get; set; }
    public string PeakName { get; set; }
    public string PeakAct { get; set; }

    // Ranked wins and games in the current act.
    public int ActWins { get; set; }
    public int ActGames { get; set; }

    public int? WinRatePercent =>
        ActGames > 0 ? (int)Math.Round(100.0 * ActWins / ActGames) : null;

    public string WinRate => WinRatePercent is { } percent ? $"{percent}%" : null;

    // Wins and losses, e.g. "38-35".
    public string ActRecord => ActGames > 0 ? $"{ActWins}-{ActGames - ActWins}" : null;

    public string PeakTooltip => PeakName is null ? null : $"Peak rank: {PeakName}" + (PeakAct is null ? "" : $" · {PeakAct}")
        + Environment.NewLine + "Highest tier with a recorded competitive win, or current rank if higher.";

    public string WinRateTooltip =>
        ActGames > 0
            ? $"Ranked this act: {ActWins} {(ActWins == 1 ? "win" : "wins")} in {ActGames} {(ActGames == 1 ? "game" : "games")}"
            : null;
}

[INotifyPropertyChanged]
public partial class MatchHistoryData
{
    [ObservableProperty]
    private int[] _previousGames;

    [ObservableProperty]
    private string[] _previousGameColours;

    // RR gained or lost in each recent ranked match, by match ID.
    public Dictionary<string, int> RrByMatch { get; } = new();

    // Riot refused to send it while limiting requests: it is asked for again after.
    public bool Refused { get; set; }
}

public class ValMap
{
    public string Name { get; set; }
    public Guid UUID { get; set; }
}

public class ValCard
{
    public string Name { get; set; } = "Undefined";
    public Uri Image { get; set; } =
        new Uri(
            "https://media.valorant-api.com/sprays/472693f9-4d87-416b-9def-3fbe2d310cc0/displayicon.png"
        );
    public Uri FullImage { get; set; } =
        new Uri(
            "https://media.valorant-api.com/sprays/472693f9-4d87-416b-9def-3fbe2d310cc0/displayicon.png"
        );
}

public class ValNameImage
{
    public string Name { get; set; } = "Undefined";
    public Uri Image { get; set; } =
        new Uri(
            "https://media.valorant-api.com/sprays/472693f9-4d87-416b-9def-3fbe2d310cc0/displayicon.png"
        );
}

public sealed record MatchScore(int Ours, int Theirs)
{
    public string Total => Ours + Theirs == 1 ? "1 round" : $"{Ours + Theirs} rounds";
}

[INotifyPropertyChanged]
public partial class MatchDetails
{
    [ObservableProperty]
    private MatchScore _score;

    [ObservableProperty]
    private string _gameMode;

    [ObservableProperty]
    private Uri _gameModeImage;

    [ObservableProperty]
    private string _map;

    [ObservableProperty]
    private Uri _mapImage;

    // The map as a tall picture, for agent select; the wide one where there's none.
    [ObservableProperty]
    private Uri _mapTallImage;

    // Where the match is hosted, e.g. "Chicago", and its GamePodID.
    [ObservableProperty]
    private string _server;

    // Your ping to it in milliseconds, or null until it's known.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PingLabel), nameof(PingColour))]
    private long? _ping;

    public string PingLabel => Ping is { } ms ? $"{ms} ms" : null;

    // Good, playable or poor.
    public string PingColour => Ping switch { null or <= 60 => "#21E6E6", <= 110 => "#FFB020", _ => "#FF5470" };

    [ObservableProperty]
    private string _serverPod;

    // "Attacking" or "Defending" during agent select (the side your team starts on), else empty.
    [ObservableProperty]
    private string _side;
}

[INotifyPropertyChanged]
public partial class Player
{
    [ObservableProperty]
    private WawpScore _seasonScore;

    [ObservableProperty]
    private string _accountLevel;

    [ObservableProperty]
    private Visibility _active = Visibility.Collapsed;

    [ObservableProperty]
    private IdentityData _identityData;

    [ObservableProperty]
    private IgnData _ignData;

    [ObservableProperty]
    private MatchHistoryData _matchHistoryData;

    [ObservableProperty]
    private PlayerUIData _playerUiData;

    [ObservableProperty]
    private RankData _rankData;

    [ObservableProperty]
    private SkinData _skinData;

    [ObservableProperty]
    private string _teamId;

    // The player's last 5 matches in the mode being played, shown in their card. Loaded after the rest.
    [ObservableProperty]
    private RecentStatsData _recentStats;

    // The player's latest finished match: tells who queued together when presences don't, and
    // their level when they hide it in game.
    public LatestMatchInfo LatestMatch { get; set; }

    // Set when they were in one of your recent matches: what happened, and green if they were
    // on your team, red if against you. Shown as a badge on their portrait.
    [ObservableProperty]
    private PlayedBeforeInfo _playedBefore;

    // Why they might be smurfing, when enough signs add up; null otherwise. A guess, shown as a
    // badge on their portrait.
    [ObservableProperty]
    private string _smurfHint;

    // In agent select: the agent they've picked, and whether it's locked in; null before they
    // pick.
    [ObservableProperty]
    private AgentPick _pick;
}

// An agent picked in agent select. Locked: locked in, rather than only hovered.
public sealed record AgentPick(Uri Image, string Name, bool Locked)
{
    public object Portrait => Helpers.RecentMatches.Portrait(Image);
    public string State => Locked ? "Locked in" : "Picking";
}

// MatchId is null when the player has no matches. Level is their account level in that match.
public sealed record LatestMatchInfo(string MatchId, Guid PartyId, DateTimeOffset Start, int Level);

// e.g. "Played against you 2 matches ago (Jett 14/3/1) · you won", and which side they were on:
// the badge is green if with you, red if against you, blue if the match details are not loaded.
public sealed record PlayedBeforeInfo(string Text, PlayedBeforeSide Side)
{
    public string Colour =>
        Side switch
        {
            PlayedBeforeSide.WithYou => "#21E6E6",
            PlayedBeforeSide.AgainstYou => "#FF5470",
            _ => "#9F7BFF"
        };

    // Their badge's icon: see Controls/Icon.
    public string Icon =>
        Side switch
        {
            PlayedBeforeSide.WithYou => "Users",
            PlayedBeforeSide.AgainstYou => "Swords",
            _ => "Again"
        };
}

public enum PlayedBeforeSide
{
    Unknown,
    WithYou,
    AgainstYou
}

// One of a player's recent matches, as their card shows it.
[INotifyPropertyChanged]
public partial class RecentMatch
{
    internal Func<RecentMatch, Helpers.SavedGame> BoardFactory { get; init; }
    public Helpers.SavedGame Leaderboard() => BoardFactory?.Invoke(this);
    // Looks up the ranks its scoreboard lacks, while the first says to, and calls the second as each loads.
    internal Func<Func<bool>, Action, System.Threading.Tasks.Task> RankLoader { get; init; }
    public string MatchId { get; init; }
    public System.Windows.Media.ImageSource AgentImage { get; init; } // shared and already decoded

    // RR gained or lost, e.g. "+21" or "-14", for ranked matches; null otherwise. It can come
    // after the match is shown, when Riot made WAWP wait for RR history.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private string _rr;

    public string Kda { get; init; } // "13/5/3"
    public string ResultColour { get; init; } // green for a win, red for a loss, grey otherwise
    public string ResultLetter { get; init; } // "W", "L" or "D"
    public string Tooltip { get; init; }

    // For the match details a click on a player opens.
    public string AgentName { get; init; } // "Jett"
    public string Map { get; init; } // "Haven"
    public string Result { get; init; } // "Win", "Loss" or "Draw"
    public string Score { get; init; } // "13-9", their team's rounds first
    public string Acs { get; init; } // "245"
    public string Headshots { get; init; } // "24%"
    public string When { get; init; } // "3h ago"

    // What the match's tile says under the agent: the RR it gave, or else how it went.
    public string Label => Rr ?? ResultLetter;
}

// A player's last few matches and their totals. Replaced as a whole when it changes.
public class RecentStatsData
{
    public List<RecentMatch> Matches { get; init; } = new();
    public string Kd { get; init; } = "-";
    public string Acs { get; init; } = "-";
    public string Headshots { get; init; } = "-";
    public string Record { get; init; } = "";

    // The same as numbers, for the smurf hint; null when there's nothing to go on.
    public double? KdValue { get; init; }
    public int? HeadshotPercent { get; init; }

    // "Loading…", "No matches in this mode", "Couldn't load matches" or, while Riot limits
    // requests, a note saying so; empty once loaded.
    public string Status { get; init; } = "";

    // Shown above them, e.g. "LAST 5 RANKED". Set before it is shown.
    public string Title { get; set; } = "";

    // Loaded (matches or none), as opposed to loading or failed.
    public bool Complete { get; set; }

    public static RecentStatsData Loading => new() { Status = "Loading…" };
    public static RecentStatsData Failed => new() { Status = "Couldn't load matches" };

    public static RecentStatsData Limited =>
        new() { Status = "Riot is limiting requests: loading again soon" };
}

[INotifyPropertyChanged]
public partial class LoadingOverlay
{
    [ObservableProperty]
    private string _content;

    [ObservableProperty]
    private string _header;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private int _progress;
}

// A seat in your party nobody is in yet, shown as an empty card in the lobby.
public sealed class OpenSeat { }
