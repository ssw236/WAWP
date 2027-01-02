using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WAWP.Helpers;
using WAWP.Objects;

namespace WAWP.ViewModels;

public partial class MatchViewModel : ObservableObject
{
    public delegate void EventAction();

    [ObservableProperty]
    private int _countdownTime = 80;

    [ObservableProperty]
    private DispatcherTimer _countTimer;

    [ObservableProperty]
    private List<Player> _leftPlayerList;

    [ObservableProperty]
    private MatchDetails _match;

    [ObservableProperty]
    private LoadingOverlay _overlay;

    [ObservableProperty]
    private string _refreshTime = "-";
    private int _resettime = 80;

    [ObservableProperty]
    private List<Player> _rightPlayerList;

    // What each table of players is called: "Your team" and "Enemy team", or "Players" in modes
    // without teams. Left is the table shown first.
    [ObservableProperty]
    private string _leftTitle = "Your team";

    [ObservableProperty]
    private string _rightTitle = "Enemy team";

    // Each team's average current rank, shown beside its name; null when not known.
    [ObservableProperty]
    private TeamAverage _leftAverage;

    [ObservableProperty]
    private TeamAverage _rightAverage;

    // Which badges players have in this match, for the banner that explains them; null when none.
    [ObservableProperty]
    private BadgeLegend _badgeLegend;

    // While Riot is limiting requests, says so and when WAWP tries again; null otherwise.
    [ObservableProperty]
    private string _rateLimitNotice;

    // True while the match is in agent select: the page shows your team as the game does there,
    // with each player's agent pick and the side you start on.
    [ObservableProperty]
    private bool _isAgentSelect;

    // In agent select: the side your team starts on, for the card beside your team.
    [ObservableProperty]
    private StartInfo _start;

    // Agent select is followed live: who's picking what, and the map, every few seconds.
    private const int AgentSelectSeconds = 2;
    private long _nextScan;

    [ObservableProperty]
    private string _pickTime = "—";

    private long? _pickDeadline;

    public static string FormatPickTime(long? milliseconds)
    {
        if (milliseconds is null)
            return "—";
        var seconds = (long)Math.Ceiling(Math.Max(0, milliseconds.Value) / 1000d);
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    private void UpdatePickTime() => PickTime = FormatPickTime(_pickDeadline - Environment.TickCount64);

    // Brings your team's agent picks and the map up to date. False if agent select couldn't be read.
    private async Task<bool> UpdatePicksAsync()
    {
        var match = Match;
        var scan = await LiveMatch.ScanAgentSelectAsync();
        if (scan is null || match != Match || !IsAgentSelect || _loading)
            return false;
        _pickDeadline = scan.Deadline ?? _pickDeadline;
        UpdatePickTime();
        foreach (var player in LeftPlayerList)
            if (player.PlayerUiData is { } ui && scan.Picks.TryGetValue(ui.Puuid, out var pick))
                player.Pick = pick;
        if (Match is not null)
            await LiveMatch.ShowMapAsync(Match, scan.MapPath).ConfigureAwait(false);
        return true;
    }

    // Above each player's last 5 matches in their card, e.g. "LAST 5 RANKED".
    private string _recentTitle = "LAST 5 MATCHES";

    public MatchViewModel()
    {
        _countTimer = new DispatcherTimer();
        _countTimer.Tick += UpdateTimersAsync;
        _countTimer.Interval = new TimeSpan(0, 0, 1);

        Match = new MatchDetails();
        Overlay = new LoadingOverlay
        {
            Header = "Loading",
            Content = "Getting Match Details",
            IsBusy = false
        };

        LeftPlayerList = new List<Player>();
        RightPlayerList = new List<Player>();
    }

    internal Checks.DetectedMatch InitialMatch { get; set; }
    public event EventAction GoHomeEvent;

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
            await GetMatchInfoAsync().ConfigureAwait(false);
        }
    }


    private bool _detached;
    private bool _tickBusy;
    private long _nextProcessCheck;

    internal void Deactivate()
    {
        _detached = true;
        GoHomeEvent = null;
        CountTimer.Tick -= UpdateTimersAsync;
        CountTimer.Stop();
    }

    private async void UpdateTimersAsync(object sender, EventArgs e)
    {
        if (IsAgentSelect) UpdatePickTime();
        if (_tickBusy || _loading || _detached) return;
        _tickBusy = true;
        try
        {
            if (_statsPending && !_statsRunning && !Tray.Hidden)
                UpdateStats();
            if (Environment.TickCount64 >= _nextProcessCheck)
            {
                _nextProcessCheck = Environment.TickCount64 + 3000;
                if (!Checks.GameRunning())
                {
                    GoHome();
                    return;
                }
            }
            await TickAsync();
        }
        catch (Exception ex)
        {
            Constants.Log.Warning("Match check failed: {Message}", ex.Message);
        }
        finally
        {
            _tickBusy = false;
        }
    }

    private async Task TickAsync()
    {
        RefreshTime = LiveMatch.InAgentSelect && !_waitingAfterDodge && !_loading ? "Live"
            : InGameShown() ? "In game"
            : CountdownTime + "s";
        var notice = !RateLimit.Active
            ? null
            : RateLimit.Waiting is { } what
                ? $"Riot limit on {what}: {RateLimit.SecondsLeft}s"
                : $"Riot rate limit: retrying in {RateLimit.SecondsLeft}s";
        if (notice != RateLimitNotice)
            RateLimitNotice = notice;
        if (LiveMatch.InAgentSelect && ((IsAgentSelect && LeftPlayerList.Count > 0) || (_waitingAfterDodge && CountdownTime > 0)))
        {
            if (_waitingAfterDodge) CountdownTime--;
            var now = Environment.TickCount64;
            if (now >= _nextScan && !_checkingAgentSelect && !_loading)
            {
                _nextScan = now + AgentSelectSeconds * 1000;
                await CheckAgentSelectAsync();
            }
            return;
        }
        if (CountdownTime <= 0)
        {
            CountdownTime = _resettime;
            // Check for match transitions separately from the local score updates.
            if (_waitingAfterDodge || CurrentPlayers().Count == 0 || EnemiesMissing())
                await GetMatchInfoAsync().ConfigureAwait(false);
            else if (!LiveMatch.InAgentSelect)
                await WatchForEndAsync().ConfigureAwait(false);
        }
        else if (CountdownTime % 3 == 0 && InGameShown())
        {
            await WatchForEndAsync(localOnly: true);
        }

        CountdownTime--;
    }

    private bool CanShowScore => LeftTitle == "Your team" && RightPlayerList?.Count > 0
        && _queueId is not ("deathmatch" or "hurm" or "ggteam" or "snowball");

    // How often a match that's being played is watched for its end. It's asked of the Riot client
    // on this PC, not Riot's servers: nothing is loaded again while the match is played. Only if
    // the client can't say is Riot asked, every MatchCheckSeconds.
    private const int MatchCheckSeconds = 15;
    private const int RiotCheckEvery = 8;
    private int _goneChecks;
    private int _menuChecks;
    private int _unknownChecks;

    private bool InGameShown() =>
        !LiveMatch.InAgentSelect && !_waitingAfterDodge && !_loading && CurrentPlayers().Count > 0 && !EnemiesMissing();

    // The match ends (played out, or remade after the first round) when the game goes back to
    // the menus: twice in a row, so a moment between rounds can't end it. A new agent select
    // loads. What failed to load, say while Riot was limiting requests, is tried again.
    private async Task WatchForEndAsync(bool localOnly = false)
    {
        if (_loading)
            return;
        var state = await LiveMatch.GetLocalGameStateAsync(CanShowScore ? Match : null).ConfigureAwait(false);
        if (_detached || _loading) return;
        _menuChecks = state == LiveMatch.GameState.Menus ? _menuChecks + 1 : 0;
        switch (state)
        {
            case LiveMatch.GameState.InGame:
                _unknownChecks = 0;
                if (localOnly) break;
                if (!RateLimit.Active && CurrentPlayers().Any(p => p.RankData?.Refused == true))
                    await GetMatchInfoAsync().ConfigureAwait(false);
                else if (!_statsRunning && !RateLimit.Active && CurrentPlayers().Any(p => p.RecentStats is not { Complete: true }))
                    UpdateStats();
                break;
            case LiveMatch.GameState.Menus when _menuChecks >= 2:
                Constants.Log.Information("The match is over; back to the lobby");
                GoHome();
                break;
            case LiveMatch.GameState.Menus:
                CountdownTime = 3;
                break;
            case LiveMatch.GameState.AgentSelect:
                Constants.Log.Information("A new agent select started; loading it");
                await GetMatchInfoAsync().ConfigureAwait(false);
                break;
            default:
                if (!localOnly && ++_unknownChecks % RiotCheckEvery == 0)
                    await CheckStillSameMatchAsync().ConfigureAwait(false);
                break;
        }
    }

    // In the first seconds of the loading screen Riot can list only your own team, or nobody.
    // Until both teams show, the match is loaded again every few seconds, for up to two minutes.
    private const int EnemyRetrySeconds = 5;
    private const int EnemyRetries = 24;
    private int _enemyRetries;

    private bool EnemiesMissing() =>
        !LiveMatch.InAgentSelect
        && _enemyRetries < EnemyRetries
        && (LeftPlayerList.Count == 0 || (_queueId != "deathmatch" && RightPlayerList.Count == 0));

    // Loads nothing again while the same match is on. A new match (or another account's) loads
    // in full; when the match is over WAWP goes back to the lobby. Only what failed to load,
    // say while Riot was limiting requests, is asked for again.
    private async Task CheckStillSameMatchAsync()
    {
        if (_loading)
            return;
        var check = await LiveMatch.CheckSameMatchAsync().ConfigureAwait(false);
        _goneChecks = check == LiveMatch.MatchCheck.Gone ? _goneChecks + 1 : 0;
        switch (check)
        {
            case LiveMatch.MatchCheck.Same:
                if (!RateLimit.Active && CurrentPlayers().Any(p => p.RankData?.Refused == true))
                    await GetMatchInfoAsync().ConfigureAwait(false);
                else if (!_statsRunning && !RateLimit.Active && CurrentPlayers().Any(p => p.RecentStats is not { Complete: true }))
                    UpdateStats();
                break;
            case LiveMatch.MatchCheck.Changed:
                Constants.Log.Information("A different match is on now; loading it");
                await GetMatchInfoAsync().ConfigureAwait(false);
                break;
            // A moment between rounds or a network hiccup can look like no match: twice in a
            // row means it's over.
            case LiveMatch.MatchCheck.Gone when _goneChecks >= 2:
                Constants.Log.Information("The match is over; back to the lobby");
                GoHome();
                break;
            // The first sign it's over is checked again soon, not in two minutes.
            case LiveMatch.MatchCheck.Gone:
                CountdownTime = 10;
                break;
        }
    }

    private void GoHome()
    {
        if (_detached) return;
        CountTimer?.Stop();
        _goneChecks = 0;
        _menuChecks = 0;
        _unknownChecks = 0;
        _enemyRetries = 0;
        // The match is over: ranks and RR have changed since they were loaded.
        Login.ForgetPlayerData();
        RecentMatches.ForgetHistory(Constants.Ppuuid);
        LiveMatch.ForgetAgentSelect();
        GoHomeEvent?.Invoke();
    }

    private bool _checkingAgentSelect;
    private bool _loading;
    private bool _waitingAfterDodge;
    private int _endedChecks;
    private string _queueId;

    // After a dodge, how long to wait here for the next agent select before going home.
    private const int WaitAfterDodgeSeconds = 300;

    // Agent select only shows your own team, and can be dodged. Every few seconds, check
    // whether it has ended: when the match starts, load it so the enemy team shows from the
    // loading screen on; when it was dodged, wait for the next agent select and load it as
    // soon as it starts.
    private async Task CheckAgentSelectAsync()
    {
        if (_checkingAgentSelect || _loading)
            return;

        _checkingAgentSelect = true;
        try
        {
            // While the Riot client on this PC says agent select is on and it can be read, it
            // hasn't ended: Riot's servers are only asked what happened when it looks over.
            var local = await LiveMatch.GetLocalGameStateAsync();
            if (_detached || _loading) return;
            var scanned = IsAgentSelect && local == LiveMatch.GameState.AgentSelect && await UpdatePicksAsync();
            var change = scanned ? LiveMatch.AgentSelectChange.None : await LiveMatch.CheckAgentSelectAsync();
            // The Riot client couldn't say, but Riot's servers say it's still on.
            if (IsAgentSelect && change == LiveMatch.AgentSelectChange.None && !scanned && local != LiveMatch.GameState.AgentSelect)
                await UpdatePicksAsync();
            // Between agent select and the match there can be a moment with neither, so a
            // dodge only counts once agent select has been gone for two checks in a row.
            _endedChecks = change == LiveMatch.AgentSelectChange.Ended ? _endedChecks + 1 : 0;
            switch (change)
            {
                case LiveMatch.AgentSelectChange.Started:
                    Constants.Log.Information("Agent select ended; loading the match");
                    CountdownTime = _resettime;
                    await GetMatchInfoAsync();
                    break;
                case LiveMatch.AgentSelectChange.NewAgentSelect:
                    Constants.Log.Information("A new agent select started; loading it");
                    CountdownTime = _resettime;
                    await GetMatchInfoAsync();
                    break;
                case LiveMatch.AgentSelectChange.Ended when _endedChecks >= 2 && !_waitingAfterDodge:
                    Constants.Log.Information("Agent select ended without a match (dodged)");
                    _waitingAfterDodge = true;
                    IsAgentSelect = false;
                    LeftPlayerList = new List<Player>();
                    RightPlayerList = new List<Player>();
                    LeftAverage = null;
                    RightAverage = null;
                    BadgeLegend = null;
                    Match = new MatchDetails();
                    Overlay = new LoadingOverlay
                    {
                        IsBusy = true,
                        Header = "Match dodged",
                        Content = "Waiting for the next agent select",
                        Progress = 0
                    };
                    CountdownTime = WaitAfterDodgeSeconds;
                    break;
            }
        }
        catch (Exception e)
        {
            Constants.Log.Error("CheckAgentSelectAsync failed: {e}", e);
        }
        finally
        {
            _checkingAgentSelect = false;
        }
    }

    [RelayCommand]
    private async Task GetMatchInfoAsync()
    {
        if (_loading || _detached)
            return;
        _loading = true;
        _waitingAfterDodge = false;
        Overlay = new LoadingOverlay
        {
            IsBusy = true,
            Header = "Loading",
            Progress = 0
        };

        try
        {
            LiveMatch newLiveMatch = new();
            var detected = InitialMatch;
            InitialMatch = null;
            if (await LiveMatch.LiveMatchChecksAsync(detected).ConfigureAwait(false))
            {
                var AllPlayers = new List<Player>();
                Overlay.Content = "Getting Player Details";
                AllPlayers = await newLiveMatch
                    .LiveMatchOutputAsync(UpdatePercentage)
                    .ConfigureAwait(false);
                if (_detached) return;
                _queueId = newLiveMatch.QueueId;

                var tables = Arrange(AllPlayers, newLiveMatch.QueueId, Constants.Ppuuid);
                LeftPlayerList = tables.First;
                RightPlayerList = tables.Second;
                LeftTitle = tables.FirstTitle;
                RightTitle = tables.SecondTitle;
                AllPlayers.Clear();

                if (LiveMatch.InAgentSelect)
                {
                    _enemyRetries = 0;
                    if (LeftPlayerList.Count == 0) CountdownTime = EnemyRetrySeconds;
                }
                else
                {
                    _resettime = MatchCheckSeconds;
                    CountdownTime = MatchCheckSeconds;
                    if (EnemiesMissing())
                    {
                        _enemyRetries++;
                        CountdownTime = EnemyRetrySeconds;
                        Constants.Log.Information("Enemy team not listed yet; trying again in {s}s", EnemyRetrySeconds);
                    }
                }

                LeftAverage = PlayerHints.AverageRank(LeftPlayerList.Select(CurrentTier));
                RightAverage = PlayerHints.AverageRank(RightPlayerList.Select(CurrentTier));

                if (!CanShowScore || LiveMatch.InAgentSelect) newLiveMatch.MatchInfo.Score = null;
                if (newLiveMatch.MatchInfo != null)
                    Match = newLiveMatch.MatchInfo;

                if (LiveMatch.InAgentSelect)
                    Tray.NotifyAgentSelect(LiveMatch.Matchid, Match?.Map, Match?.GameMode);

                Start = StartInfo.For(Match?.Side, _queueId, Match?.GameMode);
                _nextScan = 0;
                _pickDeadline = newLiveMatch.InitialPickDeadline;
                UpdatePickTime();
                IsAgentSelect = LiveMatch.InAgentSelect;
                _recentTitle = "LAST 5 " + ModeLabel(_queueId, Match?.GameMode);
                UpdateStats();

                Overlay.IsBusy = false;
            }
            else
            {
                GoHome();
            }
        }
        catch (Exception e)
        {
            CountdownTime = EnemyRetrySeconds;
            Constants.Log.Error("GetMatchInfoAsync failed: {e}", e);
        }
        finally
        {
            Overlay.IsBusy = false;
            _loading = false;
        }

        GC.Collect();
    }

    // How the players are listed: your team first, then the other. Modes without teams
    // (deathmatch) and lobbies of more than 10 are one table.
    public static (List<Player> First, List<Player> Second, string FirstTitle, string SecondTitle) Arrange(
        IReadOnlyList<Player> players,
        string queueId,
        Guid you
    )
    {
        if (queueId == "deathmatch" || players.Count > 10)
            return (players.ToList(), new List<Player>(), "Players", "");

        var blue = players.Where(p => p.TeamId == "Blue").ToList();
        var red = players.Where(p => p.TeamId == "Red").ToList();
        bool Yours(List<Player> team) => you != Guid.Empty && team.Any(p => p.PlayerUiData?.Puuid == you);
        if (Yours(red) || (blue.Count == 0 && red.Count > 0))
            return (red, blue, "Your team", "Enemy team");
        // Watching a match you're not playing in: neither team is yours.
        return Yours(blue) || red.Count == 0
            ? (blue, red, "Your team", "Enemy team")
            : (blue, red, "Blue team", "Red team");
    }

    // What the stats cover: matches in the mode being played; custom games use any mode.
    public static string ModeLabel(string queueId, string gameMode) =>
        queueId switch
        {
            "competitive" => "RANKED",
            null or "" or "custom" => "MATCHES",
            _ => string.IsNullOrEmpty(gameMode) ? queueId.ToUpperInvariant() : gameMode.ToUpperInvariant()
        };

    // Riot limits how often match history can be read, so as little of it as possible is: players'
    // latest matches and last 5 can't change while a match is played, so each is loaded once per
    // match (and again only if it failed). Refreshes during the match request none of it again.
    private Guid _statsMatchId;
    private readonly ConcurrentDictionary<Guid, LatestMatchInfo> _latestMatches = new();
    private readonly ConcurrentDictionary<Guid, RecentStatsData> _shownStats = new();
    private readonly ConcurrentDictionary<(Guid Match, Guid Player, Guid Season), byte> _scoreLoads = new();
    private readonly ConcurrentDictionary<(Guid Player, Guid Season, int Games), WawpScore> _scores = new();

    private async Task UpdateScoreAsync(Player player, Guid match)
    {
        if (player.RankData is not { ActGames: > 0 } rank || rank.CompetitiveSeason == Guid.Empty) return;
        var id = player.PlayerUiData.Puuid;
        var season = rank.CompetitiveSeason;
        var key = (id, season, rank.ActGames);
        var load = (match, id, season);
        bool Active() => !_detached && match == _statsMatchId && match == LiveMatch.Matchid;
        if (!Active()) return;
        if (_scores.TryGetValue(key, out var cached))
        {
            player.SeasonScore = cached;
            if (!cached.Partial) return;
        }
        if (!_scoreLoads.TryAdd(load, 0)) return;
        try
        {
            // Merge loaded summaries here. Lobby sync fills older gaps.
            await RecentMatches.LoadSeasonAsync(id, season, rank.ActGames, Active, score =>
            {
                if (!Active() || (_scores.TryGetValue(key, out var last) && last.Games >= score.Games)) return;
                _scores[key] = score;
                foreach (var row in CurrentPlayers().Where(p => p.PlayerUiData.Puuid == id && p.RankData?.CompetitiveSeason == season))
                    row.SeasonScore = score;
            }, backfill: false).ConfigureAwait(false);
        }
        catch (Exception ex) { Constants.Log.Warning("Season score unavailable: {Message}", ex.Message); }
        finally { _scoreLoads.TryRemove(load, out _); }
    }
    private readonly SemaphoreSlim _recentStatsLock = new(1);

    // Who was in one of your recent matches; null for players checked and not found.
    private readonly ConcurrentDictionary<Guid, PlayedBeforeInfo> _playedBefore = new();

    private List<Player> CurrentPlayers() =>
        LeftPlayerList.Concat(RightPlayerList).Where(p => p.PlayerUiData is not null).ToList();

    private static int CurrentTier(Player player) => player.RankData?.Tiers?.FirstOrDefault() ?? 0;

    // Your party's ID in this match, or Guid.Empty if you queued alone.
    private static Guid YourParty(IEnumerable<Player> players) =>
        players.FirstOrDefault(p => p.PlayerUiData.Puuid == Constants.Ppuuid)?.PlayerUiData.PartyUuid
        ?? Guid.Empty;

    // You and the players you queued with get no badges: you know who they are.
    private static bool IsYouOrYourParty(Player player, Guid yourParty) =>
        player.PlayerUiData.Puuid == Constants.Ppuuid
        || (yourParty != Guid.Empty && player.PlayerUiData.PartyUuid == yourParty);

    private static string SmurfHintFor(Player player, RecentStatsData stats, Guid yourParty)
    {
        if (IsYouOrYourParty(player, yourParty))
            return null;
        int.TryParse(player.AccountLevel, NumberStyles.None, CultureInfo.InvariantCulture, out var level);
        var rank = player.RankData;
        return PlayerHints.SmurfHint(
            level,
            CurrentTier(player),
            rank?.PeakTier ?? 0,
            stats?.KdValue,
            stats?.HeadshotPercent,
            rank?.ActWins ?? 0,
            rank?.ActGames ?? 0,
            player.SkinData?.PaidSkins
        );
    }

    // Marks the players who were in one of your recent matches. Players who hide their name
    // ("----") are left out, so a hidden player is never shown as one you met before.
    private async Task UpdatePlayedBeforeAsync(List<Player> players)
    {
        try
        {
            var yourParty = YourParty(players);
            var candidates = players
                .Where(
                    p =>
                        !IsYouOrYourParty(p, yourParty)
                        && p.IgnData?.Username is { Length: > 0 } name
                        && name != "----"
                )
                .ToList();
            foreach (var player in candidates)
                if (_playedBefore.TryGetValue(player.PlayerUiData.Puuid, out var known))
                    player.PlayedBefore = known;

            var toCheck = candidates.Where(p => !_playedBefore.ContainsKey(p.PlayerUiData.Puuid)).ToList();
            if (toCheck.Count == 0)
                return;
            var matchId = _statsMatchId;
            var found = await RecentMatches
                .PlayedBeforeAsync(Constants.Ppuuid, toCheck.Select(p => p.PlayerUiData.Puuid))
                .ConfigureAwait(false);
            if (matchId != _statsMatchId)
                return;
            foreach (var player in toCheck)
                if (found.TryGetValue(player.PlayerUiData.Puuid, out var info))
                {
                    _playedBefore[player.PlayerUiData.Puuid] = info;
                    player.PlayedBefore = info;
                }
        }
        catch (Exception e)
        {
            Constants.Log.Error("UpdatePlayedBeforeAsync failed: {e}", e);
        }
    }

    // When Riot limited requests while loading, loads what's missing once it stops.
    private bool _retryScheduled;

    private async void RetryWhenLimitEnds()
    {
        if (_retryScheduled)
            return;
        _retryScheduled = true;
        var matchId = _statsMatchId;
        try
        {
            var wait = RateLimit.Until - DateTime.UtcNow + TimeSpan.FromSeconds(2);
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait).ConfigureAwait(false);
        }
        finally
        {
            _retryScheduled = false;
        }
        if (matchId != _statsMatchId || _loading)
            return;
        // A refused rank comes with the players, so they're all loaded again (what was loaded
        // comes from memory); anything else loads with the stats.
        if (CurrentPlayers().Any(p => p.RankData?.Refused == true))
            await GetMatchInfoAsync().ConfigureAwait(false);
        else
            UpdateStats();
    }

    // Load RR and recent cards first. Party checks reuse their history and summaries.
    private volatile bool _statsRunning;
    private volatile bool _statsPending;
    private int _statsRevision;
    private async void UpdateStats()
    {
        // Keep the live transition and agent-select checks running in the tray.
        // Wait until the board is visible before starting another history batch.
        if (_detached) return;
        if (Tray.Hidden)
        {
            _statsPending = true;
            return;
        }
        _statsPending = false;
        var revision = Interlocked.Increment(ref _statsRevision);
        _statsRunning = true;
        try { await UpdateStatsAsync(revision).ConfigureAwait(false); }
        catch (Exception e) { Constants.Log.Error("Player updates failed: {Message}", e.Message); }
        finally { if (revision == _statsRevision) _statsRunning = false; }
    }

    private async Task UpdateStatsAsync(int revision)
    {
        if (_detached) return;
        var players = CurrentPlayers();
        if (LiveMatch.Matchid != _statsMatchId)
        {
            _statsMatchId = LiveMatch.Matchid;
            // Agent select became the match: your team's matches were loaded then and are kept;
            // only the enemy team's are new. Anything else is a new match.
            var keep = players
                .Select(p => p.PlayerUiData.Puuid)
                .Where(LiveMatch.WasInAgentSelect)
                .ToHashSet();
            foreach (var cache in new IEnumerable<Guid>[] { _latestMatches.Keys, _shownStats.Keys, _playedBefore.Keys })
                foreach (var puuid in cache.Where(id => !keep.Contains(id)).ToList())
                {
                    _latestMatches.TryRemove(puuid, out _);
                    _shownStats.TryRemove(puuid, out _);
                    _playedBefore.TryRemove(puuid, out _);
                }
            BadgeLegend = null;
        }
        foreach (var player in players)
        {
            var puuid = player.PlayerUiData.Puuid;
            SetLatestMatch(player, _latestMatches.GetValueOrDefault(puuid));
            player.RecentStats = _shownStats.GetValueOrDefault(puuid) ?? Titled(RecentStatsData.Loading);
            if (player.RankData is { ActGames: > 0 } rank && rank.CompetitiveSeason != Guid.Empty)
            {
                var key = (puuid, rank.CompetitiveSeason, rank.ActGames);
                if (_scores.TryGetValue(key, out var score)) player.SeasonScore = score;
                else if (puuid == Constants.Ppuuid)
                    player.SeasonScore = SeasonLedger.Read(puuid, rank.CompetitiveSeason).Score(rank.ActGames);
            }
        }

        var matchId = _statsMatchId;
        var account = Constants.Ppuuid;
        bool Active() => !_detached && revision == _statsRevision && matchId == _statsMatchId && LiveMatch.Matchid == matchId && account == Constants.Ppuuid;
        try
        {
            // RR changes only show on ranked matches, so other modes don't ask for them: Riot
            // allows few RR history requests.
            if (_queueId == "competitive")
                foreach (var player in players)
                {
                    if (!Active()) return;
                    player.MatchHistoryData = await LiveMatch
                        .GetMatchHistoryAsync(player.PlayerUiData.Puuid)
                        .ConfigureAwait(false);
                }

        }
        catch (Exception e)
        {
            Constants.Log.Error("UpdateStats failed: {e}", e);
        }

        if (!Active()) return;
        // The last 5 start right away. Who queued together is looked up beside them, ahead of them
        // in the queue: a few matches teammates share tell it, and those fill their last 5 too.
        await Task.WhenAll(LoadRecentStatsAsync(players, Active), FindPartiesEarlyAsync(players, Active))
            .ConfigureAwait(false);
        if (!Active()) return;
        foreach (var player in players.Where(p => p.LatestMatch == null))
        {
            var id = player.PlayerUiData.Puuid;
            if (RecentMatches.CachedLatest(id) is not { } latest) continue;
            _latestMatches[id] = latest;
            SetLatestMatch(player, latest);
        }
        if (RecentMatches.InferParties(players)) LiveMatch.AddPlayerParties(players);
        foreach (var player in players.Where(p => p.SeasonScore == null)) _ = UpdateScoreAsync(player, matchId);
        // Parties again, now that everyone's last 5 are loaded too.
        if (await RecentMatches.FindPartiesAsync(players, Active).ConfigureAwait(false))
            LiveMatch.AddPlayerParties(players);
        await UpdatePlayedBeforeAsync(players).ConfigureAwait(false);
        if (LiveMatch.Matchid == _statsMatchId)
            BadgeLegend = PlayerHints.Legend(players);
        if (
            RateLimit.Active
            && players.Any(
                p =>
                    p.RecentStats is not { Complete: true }
                    || p.RankData?.Refused == true
                    || p.MatchHistoryData?.Refused == true
            )
        )
            RetryWhenLimitEnds();
    }

    private static async Task FindPartiesEarlyAsync(List<Player> players, Func<bool> active)
    {
        await RecentMatches.LoadHistoriesAsync(players).ConfigureAwait(false);
        if (!active() || !await RecentMatches.FindPartiesAsync(players, active, first: true).ConfigureAwait(false))
            return;
        LiveMatch.AddPlayerParties(players);
        var yourParty = YourParty(players);
        foreach (var player in players.Where(p => IsYouOrYourParty(p, yourParty)))
            player.SmurfHint = null;
    }

    // In a match Riot sends no level for players who hide theirs; their latest match has it.
    private static void SetLatestMatch(Player player, LatestMatchInfo latest)
    {
        player.LatestMatch = latest;
        if (latest?.Level > 0 && player.AccountLevel == LiveMatch.LevelText(0))
            player.AccountLevel = LiveMatch.LevelText(latest.Level);
    }

    private RecentStatsData Titled(RecentStatsData stats)
    {
        stats.Title = _recentTitle;
        return stats;
    }

    // The last 5 matches of the players that don't have them yet.
    private async Task LoadRecentStatsAsync(List<Player> players, Func<bool> active)
    {
        if (players.Count == 0)
            return;
        await _recentStatsLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!active()) return;
            var queue = _queueId;
            var matchId = _statsMatchId;
            // Players can be in the list twice over: a refresh may have come in while an
            // earlier load was running, which loaded some of them meanwhile.
            var missing = new List<Player>();
            foreach (var player in players)
            {
                if (_shownStats.TryGetValue(player.PlayerUiData.Puuid, out var shown))
                {
                    // RR history Riot made WAWP wait for shows once it's loaded.
                    RecentMatches.AddRr(shown, player.MatchHistoryData?.RrByMatch);
                    player.RecentStats = shown;
                    player.SmurfHint = SmurfHintFor(player, shown, YourParty(players));
                    if (!shown.Complete) missing.Add(player);
                }
                else
                {
                    player.RecentStats = Titled(RecentStatsData.Loading);
                    missing.Add(player);
                }
            }

            await Task.WhenAll(
                    missing.Select(async player =>
                    {
                        var stats = await RecentMatches
                            .GetAsync(player.PlayerUiData.Puuid, queue, active, partial =>
                            {
                                if (!active() || partial.Matches.Count < player.RecentStats.Matches.Count) return;
                                RecentMatches.AddRr(partial, player.MatchHistoryData?.RrByMatch);
                                _shownStats[player.PlayerUiData.Puuid] = player.RecentStats = Titled(partial);
                            })
                            .ConfigureAwait(false);
                        if (!active() || matchId != _statsMatchId)
                            return;
                        // The RR changes loaded first; ranked matches show theirs.
                        RecentMatches.AddRr(stats, player.MatchHistoryData?.RrByMatch);
                        if (!stats.Complete && stats.Matches.Count < player.RecentStats.Matches.Count) return;
                        player.RecentStats = Titled(stats);
                        player.SmurfHint = SmurfHintFor(player, stats, YourParty(players));
                        if (stats.Complete || stats.Matches.Count > 0)
                            _shownStats[player.PlayerUiData.Puuid] = stats;
                        _ = UpdateScoreAsync(player, matchId);
                        _ = RecentMatches.SaveMineAsync(player, cachedOnly: true);
                    })
                )
                .ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Constants.Log.Error("LoadRecentStatsAsync failed: {e}", e);
        }
        finally
        {
            _recentStatsLock.Release();
        }
    }

    private void UpdatePercentage(int percentage)
    {
        Overlay.Progress = percentage;
    }
}
