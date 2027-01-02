using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WAWP.Helpers;
using WAWP.Objects;
using static WAWP.Helpers.Login;

namespace WAWP.ViewModels;

public partial class HomeViewModel : ObservableObject
{
    public delegate void EventAction();

    [ObservableProperty]
    private int _countdownTime = 20;

    [ObservableProperty]
    private DispatcherTimer _countTimer;
    private Guid _partyId;
    private long _partyVersion;
    private long _nextPartyProbe;
    private long _nextPartyDetails;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Lineup))]
    private List<Player> _playerList;

    // The party as the game's lobby shows it: you in the middle, the others either side of you
    // (the next to your left, then right, then outside those), and the seats left open. Each item
    // is a Player or an OpenSeat.
    public List<object> Lineup => CustomGroups == null ? ArrangeLineup(PlayerList, Constants.Ppuuid) : null;

    public sealed record LobbyGroup(string Title, string Colour, List<object> Seats, int Count);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Lineup))]
    [NotifyPropertyChangedFor(nameof(LobbyTitle))]
    private List<LobbyGroup> _customGroups;
    public string LobbyTitle => CustomGroups == null ? "Lobby" : "Custom lobby";

    partial void OnPlayerListChanged(List<Player> value) =>
        CustomGroups = value?.Count > PartySeats ? Groups(value, new Membership()) : null;

    public void SetParty(List<Player> players, Membership custom)
    {
        PlayerList = players;
        if (custom != null && players.Count > 0)
            CustomGroups = Groups(players, custom);
    }

    private static List<LobbyGroup> Groups(List<Player> players, Membership membership)
    {
        var remaining = players.ToList();
        var groups = new List<LobbyGroup>();
        void Add(string title, string colour, PartySeat[] roster, bool team = false)
        {
            var seats = new List<object>();
            foreach (var seat in roster ?? Array.Empty<PartySeat>())
            {
                var player = remaining.FirstOrDefault(p => p.PlayerUiData?.Puuid == seat?.Subject);
                if (player != null && remaining.Remove(player)) seats.Add(player);
            }
            var count = seats.Count;
            if (team) while (seats.Count < PartySeats) seats.Add(new OpenSeat());
            if (seats.Count > 0) groups.Add(new(title, colour, seats, count));
        }
        Add("Team 1", "#21E6E6", membership.TeamOne, true);
        Add("Team 2", "#FF5470", membership.TeamTwo, true);
        Add("Team 1 coaches", "#21E6E6", membership.TeamOneCoaches);
        Add("Team 2 coaches", "#FF5470", membership.TeamTwoCoaches);
        Add("Observers", "#9F7BFF", membership.TeamSpectate);
        // Missing team information must not turn into guessed assignments or a single tall stack.
        if (remaining.Count == players.Count) groups.Clear();
        foreach (var batch in remaining.Chunk(PartySeats))
            groups.Add(new("Unassigned", "#D6D9E6", batch.Cast<object>().ToList(), batch.Length));
        return groups;
    }

    public const int PartySeats = 5;

    public static List<object> ArrangeLineup(IReadOnlyList<Player> players, Guid you)
    {
        if (players is not { Count: > 0 })
            return null;
        var ordered = players
            .OrderByDescending(p => p.PlayerUiData?.Puuid == you || p.PlayerUiData?.IsYou == true)
            .ToList();
        if (ordered.Count > PartySeats) return null;
        // Seat order outward from the middle: 2 (you), 1, 3, 0, 4.
        int[] seats = { 2, 1, 3, 0, 4 };
        var lineup = Enumerable.Range(0, PartySeats).Select(_ => (object)new OpenSeat()).ToList();
        for (var i = 0; i < ordered.Count; i++)
            lineup[seats[i]] = ordered[i];
        return lineup;
    }

    [ObservableProperty]
    private string _refreshTime = "-";

    // What WAWP needs before it can show a match: the game running, being signed in through
    // it, and a match to show. Null until first checked.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusTitle))]
    [NotifyPropertyChangedFor(nameof(StatusDetail))]
    [NotifyPropertyChangedFor(nameof(StatusLine))]
    private bool? _valorantOk;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusTitle))]
    [NotifyPropertyChangedFor(nameof(StatusDetail))]
    [NotifyPropertyChangedFor(nameof(StatusLine))]
    private bool? _accountOk;

    [ObservableProperty]
    private bool? _matchOk;

    [ObservableProperty]
    private SavedGame _selectedGame;

    [RelayCommand]
    private void OpenGame(SavedGame game) => SelectedGame = game;

    [RelayCommand]
    private void CloseGame() => SelectedGame = null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedGames))]
    private OfflineHistory _savedGames;
    public bool HasSavedGames => SavedGames != null;

    [ObservableProperty]
    private Uri _mapArt;

    private void LoadOffline()
    {
        var latest = OfflineHistory.Read();
        if (latest?.Saved != SavedGames?.Saved) SavedGames = latest;
        if (SavedGames != null || MapArt != null) return;
        try
        {
            var path = System.IO.Path.Combine(Constants.LocalAppDataPath, "ValAPI", "maps.json");
            if (!System.IO.File.Exists(path)) return;
            var maps = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, ValMap>>(System.IO.File.ReadAllText(path));
            // One static background until the first sync, with no map picker.
            MapArt = maps?.Values.Where(m => m != null).OrderBy(m => m.Name)
                .Select(m => ValApi.MapArtwork(m.UUID)).FirstOrDefault(art => art != null);
        }
        catch (Exception ex)
        {
            Constants.Log.Warning("Map background unavailable: {Message}", ex.Message);
        }
    }

    public HomeViewModel()
    {
        _countTimer = new DispatcherTimer();
        _countTimer.Tick += UpdateTimersAsync;
        _countTimer.Interval = new TimeSpan(0, 0, 1);
        // The game was signed in to another account: the party shown was the other account's.
        AccountChanged += ResetParty;
    }

    private void ResetParty()
    {
        PlayerList = null;
        _rankedStats.Clear();
        _partyId = Guid.Empty;
        _partyVersion = _nextPartyProbe = _nextPartyDetails = 0;
    }

    private bool _detached;

    internal void Deactivate()
    {
        _detached = true;
        GoMatchEvent = null;
        CountTimer.Tick -= UpdateTimersAsync;
        CountTimer.Stop();
        AccountChanged -= ResetParty;
    }

    // What the lobby says while there's no party to show.
    public string StatusTitle =>
        ValorantOk switch
        {
            null => "Looking for VALORANT",
            false => "VALORANT isn't running",
            true when AccountOk == false => "Couldn't sign in",
            _ => "Waiting for a match"
        };

    public string StatusDetail =>
        ValorantOk switch
        {
            null => "",
            false => "Open VALORANT once with WAWP to save your recent games for offline viewing.",
            true when AccountOk == false => "WAWP signs in through the running game. Open Settings to try again.",
            _ => "Players show here as soon as agent select starts."
        };

    // The same in a few words, for the status line under the party.
    public string StatusLine =>
        ValorantOk switch
        {
            null => "",
            false => "Waiting for VALORANT",
            true when AccountOk == false => "Not signed in",
            _ => "Waiting for a match"
        };

    public event EventAction GoMatchEvent;

    [RelayCommand]
    private async Task LoadNowAsync()
    {
        CountdownTime = 20;
        await UpdateChecksAsync(true).ConfigureAwait(false);
    }

    [ObservableProperty]
    private bool _paused;

    partial void OnPausedChanged(bool value)
    {
        if (value)
        {
            CountTimer.Stop();
            RefreshTime = "-";
        }
        else if (!_detached) CountTimer.Start();
    }

    [RelayCommand]
    private async Task PassiveLoadCheckAsync()
    {
        if (!_countTimer.IsEnabled)
        {
            _countTimer.Start();
            _wasHidden = Tray.Hidden;
            await UpdateChecksAsync(!_wasHidden).ConfigureAwait(false);
        }
    }


    private volatile bool _wasHidden;
    private bool _resumeHistory;
    private bool _checking;
    private bool _loadingParty;
    private long _nextLocalCheck;
    private long _nextConfirmation;

    private async void UpdateTimersAsync(object sender, EventArgs e)
    {
        if (_checking || _detached) return;
        var hidden = Tray.Hidden;
        if (_wasHidden && !hidden)
        {
            CountdownTime = 0;
            _resumeHistory = true;
        }
        _wasHidden = hidden;
        RefreshTime = CountdownTime + "s";
        if (CountdownTime <= 0)
        {
            CountdownTime = hidden ? 20 : 15;
            await UpdateChecksAsync(false);
        }
        else if (Environment.TickCount64 >= _nextLocalCheck)
        {
            _nextLocalCheck = Environment.TickCount64 + 2000;
            await RunCheckAsync(false, true);
        }
        CountdownTime--;
    }

    [RelayCommand]
    private Task UpdateChecksAsync(bool forcePartyUpdate) => RunCheckAsync(forcePartyUpdate, false);

    // Local presence catches transitions between the slower account and server checks.
    private async Task RunCheckAsync(bool forcePartyUpdate, bool localOnly)
    {
        if (_checking || _detached) return;
        _checking = true;
        try
        {
            var running = Checks.GameRunning();
            if (localOnly && !running && ValorantOk == false) return;
            if (localOnly && running && AccountOk == true)
            {
                var presence = await LiveMatch.LocalPresenceAsync();
                var state = LiveMatch.StateOf(presence?.EffectiveSessionLoopState);
                if (state == LiveMatch.GameState.Menus && !Tray.Hidden && MatchOk != true &&
                    PartyChanged(presence, _partyId, _partyVersion, PlayerList?.Count ?? 0) &&
                    Environment.TickCount64 >= _nextPartyProbe)
                    _ = RefreshMembersAsync(presence, false);
                if (!Checks.ActiveState(state) || Environment.TickCount64 < _nextConfirmation) return;
                _nextConfirmation = Environment.TickCount64 + 5000;
                if (!_detached && await Checks.FindMatchAsync(state == LiveMatch.GameState.AgentSelect) is { } found)
                    EnterMatch(found);
                return;
            }
            await RefreshLobbyAsync(running, forcePartyUpdate);
        }
        catch (Exception ex)
        {
            Constants.Log.Warning("Lobby check failed: {Message}", ex.Message);
        }
        finally
        {
            _checking = false;
        }
    }

    internal Checks.DetectedMatch Detected { get; private set; }

    private void EnterMatch(Checks.DetectedMatch found)
    {
        if (_detached) return;
        Detected = found;
        MatchOk = true;
        CountTimer.Stop();
        GoMatchEvent?.Invoke();
    }

    private async Task RefreshLobbyAsync(bool running, bool forcePartyUpdate)
    {
        if (!running || !await Checks.CheckLocalAsync())
        {
            ResetParty();
            if (!Tray.Hidden) LoadOffline();
            ValorantOk = false;
            AccountOk = false;
            MatchOk = false;
            // The party goes with the game: the lobby says what WAWP is waiting for instead.
            PlayerList = null;
            return;
        }
        SelectedGame = null;
        SavedGames = null;
        MapArt = null;
        ValorantOk = true;

        // Asked of the game each time, so switching accounts in it shows the new account.
        var signedIn = await FollowSignedInAccountAsync();
        if (_detached) return;
        if (!signedIn)
        {
            AccountOk = false;
            MatchOk = false;
            return;
        }
        AccountOk = true;

        if (await Checks.FindMatchAsync() is { } found)
        {
            EnterMatch(found);
            return;
        }
        if (_detached) return;
        MatchOk = false;
        LiveMatch.ForgetHidden();

        if (!Tray.Hidden || forcePartyUpdate)
            _ = RefreshMembersAsync(null, forcePartyUpdate);
    }

    public static bool PartyChanged(PresencesPrivate local, Guid party, long version, int count)
    {
        if (local == null) return false;
        var size = local.PartyPresenceData?.PartySize > 0 ? local.PartyPresenceData.PartySize : local.PartySize;
        var revision = local.PartyPresenceData?.PartyVersion > 0 ? local.PartyPresenceData.PartyVersion : local.PartyVersion;
        return (local.EffectivePartyId != Guid.Empty && local.EffectivePartyId != party)
            || (size > 0 && size != count) || (revision > 0 && revision != version);
    }

    private async Task RefreshMembersAsync(PresencesPrivate local, bool force)
    {
        if (_loadingParty || _detached) return;
        _loadingParty = true;
        _nextPartyProbe = Environment.TickCount64 + 4000;
        var account = Constants.Ppuuid;
        try
        {
            var live = new LiveMatch();
            if (await live.CheckAndSetPartyIdAsync())
            {
                local ??= await LiveMatch.LocalPresenceAsync();
                var reload = force || Environment.TickCount64 >= _nextPartyDetails;
                var (players, custom, id) = await live.PartyOutputAsync(reload ? null : PlayerList, local);
                if (players == null || _detached || MatchOk == true || ValorantOk != true || account != Constants.Ppuuid) return;
                _partyId = id;
                _partyVersion = local?.PartyPresenceData?.PartyVersion > 0 ? local.PartyPresenceData.PartyVersion : local?.PartyVersion ?? 0;
                if (reload) _nextPartyDetails = Environment.TickCount64 + 120000;
                var resume = _resumeHistory;
                _resumeHistory = false;
                if (PlayerList?.SequenceEqual(players) == true &&
                    ((custom == null && CustomGroups == null) ||
                    (custom != null && CustomGroups != null && SameGroups(CustomGroups, Groups(players, custom)))))
                {
                    if (resume) _ = LoadRankedStatsAsync(PlayerList);
                    return;
                }
                foreach (var player in players) ShowRankedStats(player);
                SetParty(players, custom);
                _ = LoadRankedStatsAsync(players);
            }
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetPartyPlayerInfoAsync failed: {e}", e);
        }
        finally
        {
            _loadingParty = false;
        }
    }

    private static bool SameGroups(List<LobbyGroup> old, List<LobbyGroup> next) =>
        old.Count == next.Count && old.Zip(next).All(pair => pair.First.Title == pair.Second.Title &&
            pair.First.Seats.OfType<Player>().SequenceEqual(pair.Second.Seats.OfType<Player>()));

    // Each party member's last 5 ranked matches, shown on their card as in a match. Kept for a
    // while, since the roster is checked regularly (a new lobby after each match
    // loads them again).
    private const string RankedTitle = "LAST 5 RANKED";
    private static readonly TimeSpan RankedStatsAge = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<Guid, (DateTime At, RecentStatsData Stats)> _rankedStats = new();
    private readonly SemaphoreSlim _rankedStatsLock = new(1, 1);

    // Shows the player's matches if they're loaded (even if due to load again), or that they're
    // loading. Returns whether they're to be loaded.
    private bool ShowRankedStats(Player player)
    {
        if (_rankedStats.TryGetValue(Puuid(player), out var shown))
        {
            // RR history that Riot made WAWP wait for shows once it's loaded.
            RecentMatches.AddRr(shown.Stats, player.MatchHistoryData?.RrByMatch);
            player.RecentStats = shown.Stats;
            return DateTime.UtcNow - shown.At > RankedStatsAge;
        }
        var loading = RecentStatsData.Loading;
        loading.Title = RankedTitle;
        player.RecentStats = loading;
        return true;
    }

    private async Task LoadRankedStatsAsync(List<Player> players)
    {
        // One load at a time: a refresh that comes in meanwhile waits, then shows what it loaded.
        await _rankedStatsLock.WaitAsync().ConfigureAwait(false);
        try
        {
            bool Active() => !_detached && !_wasHidden && MatchOk == false && ValorantOk == true && ReferenceEquals(PlayerList, players);
            if (!Active()) return;
            await Task.WhenAll(
                    players
                        .Where(ShowRankedStats)
                        .Select(async player =>
                        {
                            var puuid = Puuid(player);
                            var stats = await RecentMatches
                                .GetAsync(puuid, "competitive", Active)
                                .ConfigureAwait(false);
                            if (!Active()) return;
                            RecentMatches.AddRr(stats, player.MatchHistoryData?.RrByMatch);
                            stats.Title = RankedTitle;
                            if (stats.Complete)
                                _rankedStats[puuid] = (DateTime.UtcNow, stats);
                            // If they couldn't be loaded again, the ones loaded before stay.
                            else if (_rankedStats.ContainsKey(puuid))
                                return;
                            player.RecentStats = stats;
                            _ = RecentMatches.SaveMineAsync(player, active: Active);
                        })
                )
                .ConfigureAwait(false);
            // Everyone's WAWP Score, from the matches loaded so far: nothing more is asked of Riot.
            foreach (var player in players.Where(p => p.RankData is { ActGames: > 0 } && Puuid(p) != Constants.Ppuuid))
                await RecentMatches.LoadSeasonAsync(Puuid(player), player.RankData.CompetitiveSeason, player.RankData.ActGames,
                    Active, score => player.SeasonScore = score, backfill: false).ConfigureAwait(false);
            // Yours covers the whole act, filled in over time.
            var me = players.FirstOrDefault(p => Puuid(p) == Constants.Ppuuid);
            if (me?.RankData is { ActGames: > 0 } rank)
            {
                var id = Puuid(me);
                await RecentMatches.LoadSeasonAsync(id, rank.CompetitiveSeason, rank.ActGames,
                    () => !_detached && !_wasHidden && MatchOk == false && ValorantOk == true && Constants.Ppuuid == id
                        && ReferenceEquals(PlayerList, players), score => me.SeasonScore = score).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            Constants.Log.Error("LoadRankedStatsAsync failed: {e}", e);
        }
        finally
        {
            _rankedStatsLock.Release();
        }
    }

    private static Guid Puuid(Player player) => player.PlayerUiData?.Puuid ?? Guid.Empty;
}
