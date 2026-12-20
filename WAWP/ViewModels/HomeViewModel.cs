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
    private int _cycle = 3;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Lineup))]
    private List<Player> _playerList;

    // The party as the game's lobby shows it: you in the middle, the others either side of you
    // (the next to your left, then right, then outside those), and the seats left open. Each item
    // is a Player or an OpenSeat.
    public List<object> Lineup => ArrangeLineup(PlayerList, Constants.Ppuuid);

    public const int PartySeats = 5;

    public static List<object> ArrangeLineup(IReadOnlyList<Player> players, Guid you)
    {
        if (players is not { Count: > 0 })
            return null;
        // Custom game parties can be larger: then everyone in a row, you first.
        var ordered = players
            .OrderByDescending(p => p.PlayerUiData?.Puuid == you || p.PlayerUiData?.IsYou == true)
            .ToList();
        if (ordered.Count > PartySeats)
            return ordered.Cast<object>().ToList();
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
    private List<ValMap> _maps;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MapArt))]
    private ValMap _preview;

    public Uri MapArt => Preview == null ? null : OfflineHistory.Artwork(Preview.UUID);

    [RelayCommand]
    private void BrowseMap(string direction)
    {
        if (Maps is not { Count: > 0 }) return;
        var step = direction == "next" ? 1 : -1;
        Preview = Maps[(Maps.IndexOf(Preview) + step + Maps.Count) % Maps.Count];
    }

    private void LoadOffline()
    {
        var latest = OfflineHistory.Read();
        if (latest?.Saved != SavedGames?.Saved) SavedGames = latest;
        if (SavedGames != null || Maps is { Count: > 0 }) return;
        try
        {
            var path = System.IO.Path.Combine(Constants.LocalAppDataPath, "ValAPI", "maps.json");
            if (!System.IO.File.Exists(path)) return;
            var maps = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, ValMap>>(System.IO.File.ReadAllText(path));
            Maps = maps?.Values.Where(m => m != null && OfflineHistory.Artwork(m.UUID) != null)
                .DistinctBy(m => m.UUID).OrderBy(m => m.Name).ToList();
            Preview = Maps?.FirstOrDefault();
        }
        catch (Exception ex)
        {
            Constants.Log.Warning("Map gallery unavailable: {Message}", ex.Message);
        }
    }

    public HomeViewModel()
    {
        _countTimer = new DispatcherTimer();
        _countTimer.Tick += UpdateTimersAsync;
        _countTimer.Interval = new TimeSpan(0, 0, 1);
        // The game was signed in to another account: the party shown was the other account's.
        AccountChanged += () =>
        {
            PlayerList = null;
            _rankedStats.Clear();
            _cycle = 0;
        };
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

    [RelayCommand]
    private void PassiveLoadAsync()
    {
        if (!_countTimer.IsEnabled)
            _countTimer.Start();
    }

    [RelayCommand]
    private async Task PassiveLoadCheckAsync()
    {
        if (!_countTimer.IsEnabled)
        {
            _countTimer.Start();
            await UpdateChecksAsync(true).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private void StopPassiveLoadAsync()
    {
        _countTimer.Stop();
        RefreshTime = "-";
    }

    private bool _wasHidden;

    private async void UpdateTimersAsync(object sender, EventArgs e)
    {
        var hidden = Tray.Hidden;
        // Back from the tray: show what's current straight away.
        if (_wasHidden && !hidden)
            CountdownTime = 0;
        _wasHidden = hidden;

        RefreshTime = CountdownTime + "s";
        if (CountdownTime <= 0)
        {
            // While hidden nobody sees the party, so only the game and a match are looked for,
            // and less often; agent select still opens the match (and its notification).
            CountdownTime = hidden ? HiddenCheckSeconds : 15;
            await UpdateChecksAsync(false).ConfigureAwait(false);
        }

        CountdownTime--;
    }

    private const int HiddenCheckSeconds = 20;

    // Riot Client can keep its lockfile after the game closes.
    private static bool GameRunning()
    {
        var processes = System.Diagnostics.Process.GetProcessesByName("VALORANT-Win64-Shipping");
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    // Checks, in order, that the game is running, that WAWP is signed in through it (signing in
    // if it isn't), and whether there's a match: if so the match view opens, and otherwise the
    // party is shown, looked up again every few checks.
    [RelayCommand]
    private async Task UpdateChecksAsync(bool forcePartyUpdate)
    {
        if (!GameRunning() || !await Checks.CheckLocalAsync().ConfigureAwait(false))
        {
            _cycle = 0;
            LoadOffline();
            ValorantOk = false;
            AccountOk = false;
            MatchOk = false;
            // The party goes with the game: the lobby says what WAWP is waiting for instead.
            PlayerList = null;
            return;
        }
        SelectedGame = null;
        SavedGames = null;
        Preview = null;
        Maps = null;
        ValorantOk = true;

        // Asked of the game each time, so switching accounts in it shows the new account.
        var signedIn = await FollowSignedInAccountAsync().ConfigureAwait(false);
        if (!signedIn)
        {
            AccountOk = false;
            MatchOk = false;
            return;
        }
        AccountOk = true;

        if (await Checks.CheckMatchAsync().ConfigureAwait(false))
        {
            MatchOk = true;
            CountTimer?.Stop();
            GoMatchEvent?.Invoke();
            return;
        }
        MatchOk = false;

        if (forcePartyUpdate)
        {
            _cycle++;
            await GetPartyPlayerInfoAsync().ConfigureAwait(false);
        }
        else if (_wasHidden)
        {
            // Loaded as soon as the window is back.
            _cycle = 0;
        }
        else
        {
            if (_cycle == 0)
            {
                await GetPartyPlayerInfoAsync().ConfigureAwait(false);
                _cycle = 3;
            }

            _cycle--;
        }
    }

    [RelayCommand]
    private async Task GetPartyPlayerInfoAsync()
    {
        try
        {
            LiveMatch newLiveMatch = new();
            if (await newLiveMatch.CheckAndSetPartyIdAsync().ConfigureAwait(false))
            {
                var players = await newLiveMatch.PartyOutputAsync().ConfigureAwait(false);
                // Shown at once with what's loaded already, so the cards don't change size.
                foreach (var player in players)
                    ShowRankedStats(player);
                if (ValorantOk != true) return;
                PlayerList = players;
                _ = LoadRankedStatsAsync(players);
            }
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetPartyPlayerInfoAsync failed: {e}", e);
        }

        GC.Collect();
    }

    // Each party member's last 5 ranked matches, shown on their card as in a match. Kept for a
    // while, since the party is looked up again every 45 seconds (a new lobby after each match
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
            await Task.WhenAll(
                    players
                        .Where(ShowRankedStats)
                        .Select(async player =>
                        {
                            var puuid = Puuid(player);
                            var stats = await RecentMatches
                                .GetAsync(puuid, "competitive")
                                .ConfigureAwait(false);
                            RecentMatches.AddRr(stats, player.MatchHistoryData?.RrByMatch);
                            stats.Title = RankedTitle;
                            if (stats.Complete)
                                _rankedStats[puuid] = (DateTime.UtcNow, stats);
                            // If they couldn't be loaded again, the ones loaded before stay.
                            else if (_rankedStats.ContainsKey(puuid))
                                return;
                            player.RecentStats = stats;
                            _ = RecentMatches.SaveMineAsync(player);
                        })
                )
                .ConfigureAwait(false);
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
