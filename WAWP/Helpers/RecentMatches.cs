using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WAWP.Objects;
using RestSharp;
using static WAWP.Helpers.Login;

namespace WAWP.Helpers;

// Each player's last few matches (agent, kills/deaths/assists, combat score, headshot rate and
// result) from Riot's match history. A match's details are the same for everyone in it and
// never change, so each match is fetched once and kept as a small summary.
public static partial class RecentMatches
{
    public const int Count = 5;

    // Queued together in their latest match only counts if that match was this recent.
    private static readonly TimeSpan PartyMatchWindow = TimeSpan.FromHours(3);

    // Lobby, picks, match rows and season sync share the same per-endpoint budgets.
    private static readonly RequestPacer Details = new(3100);
    private static readonly RequestPacer History = new(1100);

    public sealed class RequestPacer(int spacingMs)
    {
        private readonly SemaphoreSlim _gate = new(1);
        // Ordinary requests queue here first, so one marked first waits for one of them at most.
        private readonly SemaphoreSlim _line = new(1);
        private long _next;
        private long _slowUntil;
        public int Spacing => Environment.TickCount64 < _slowUntil ? spacingMs * 2 : spacingMs;
        public void BackOff() => _slowUntil = Environment.TickCount64 + 15 * 60_000;
        public async Task<T> RunAsync<T>(Func<Task<T>> send, Func<bool> blocked, bool first = false) where T : class
        {
            if (first) return await SendAsync(send, blocked).ConfigureAwait(false);
            await _line.WaitAsync().ConfigureAwait(false);
            try { return await SendAsync(send, blocked).ConfigureAwait(false); }
            finally { _line.Release(); }
        }
        private async Task<T> SendAsync<T>(Func<Task<T>> send, Func<bool> blocked) where T : class
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (blocked()) return null;
                var delay = _next - Environment.TickCount64;
                if (delay > 0) await Task.Delay((int)delay).ConfigureAwait(false);
                if (blocked()) return null;
                _next = Environment.TickCount64 + Spacing;
                return await send().ConfigureAwait(false);
            }
            finally { _gate.Release(); }
        }
    }
    private static readonly ConcurrentDictionary<string, Lazy<Task<MatchSummary>>> Summaries =
        new();

    private sealed record PlayerLine(
        Guid Agent,
        string TeamId,
        Guid PartyId,
        int Kills,
        int Deaths,
        int Assists,
        int Score,
        int Rounds,
        int Headshots,
        int Bodyshots,
        int Legshots,
        int Level,
        int Tier,
        int Damage,
        bool Hidden,
        string RiotId
    );

    private sealed record TeamLine(bool Won, int RoundsWon);

    private sealed record MatchSummary(
        string MatchId,
        string MapId,
        string Queue,
        DateTimeOffset Start,
        Dictionary<Guid, PlayerLine> Players,
        Dictionary<string, TeamLine> Teams,
        Guid Season,
        Dictionary<Guid, RoundTotals> Performance,
        string[] RoundWinners
    );

    // Shows each ranked match's RR gain or loss, from the player's RR history (which loads with
    // their rank).
    public static void AddRr(RecentStatsData stats, IReadOnlyDictionary<string, int> rrByMatch)
    {
        if (stats?.Matches is null || rrByMatch is null)
            return;
        foreach (var match in stats.Matches)
            if (match.MatchId is not null && rrByMatch.TryGetValue(match.MatchId, out var change))
                match.Rr = change > 0 ? $"+{change}" : change.ToString(CultureInfo.InvariantCulture);
    }

    // A player's last 5 matches in the mode being played (ranked, unrated, swiftplay...);
    // custom games use any mode.
    public static async Task<RecentStatsData> GetAsync(Guid puuid, string queueId,
        Func<bool> active = null, Action<RecentStatsData> progress = null)
    {
        if (puuid == Guid.Empty)
            return Failed;
        try
        {
            var queue = queueId is null or "" or "custom" ? null : queueId;
            var history = await GetHistoryAsync(puuid).ConfigureAwait(false);
            if (history is null)
                return Failed;
            var ids = history
                .Where(h => queue is null || h.QueueId == queue)
                .Select(h => h.MatchId)
                .Take(Count)
                .ToList();
            // Mostly played other modes lately: ask for this mode's matches alone.
            if (ids.Count < Count && queue is not null && history.Count >= HistoryPage)
                ids = await GetModeHistoryAsync(puuid, queue).ConfigureAwait(false);
            if (ids is null)
                return Failed;

            // Queue at most one new detail per player. Cached matches still show immediately.
            var loaded = new List<MatchSummary>();
            foreach (var match in ids.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (active?.Invoke() == false) return Failed;
                var game = await GetSummaryAsync(match, active).ConfigureAwait(false);
                if (game == null || !game.Players.ContainsKey(puuid)) continue;
                loaded.Add(game);
                if (progress != null && loaded.Count < ids.Count)
                {
                    var snapshot = Build(puuid, loaded);
                    snapshot.Complete = false;
                    progress(snapshot);
                }
            }
            if (ids.Count > 0 && loaded.Count == 0)
                return Failed;
            var result = Build(puuid, loaded);
            if (loaded.Count < ids.Count) result.Complete = false;
            return result;
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches.GetAsync failed: {e}", e);
            return Failed;
        }
    }

    // Reuse the history and summaries loaded for the lobby or match. Only fill gaps for
    // the signed-in player's five most recent games, regardless of the current queue.
    public static async Task SaveMineAsync(Player player, bool cachedOnly = false, Func<bool> active = null)
    {
        var id = player.PlayerUiData?.Puuid ?? Guid.Empty;
        if (id == Guid.Empty || id != Constants.Ppuuid) return;
        try
        {
            var history = CachedHistory(id)?.Take(Count).ToList();
            if (history is not { Count: > 0 }) return;
            var fetched = DateTimeOffset.UtcNow;
            var games = new List<SavedGame>();
            var summaries = new List<MatchSummary>();
            var previous = OfflineHistory.Read();
            foreach (var entry in history)
            {
                if (id != Constants.Ppuuid || active?.Invoke() == false) return;
                var game = cachedOnly ? CachedSummary(entry.MatchId) : await GetSummaryAsync(entry.MatchId, active).ConfigureAwait(false);
                if (game == null || !game.Players.TryGetValue(id, out var me)) continue;
                var stats = Build(id, new[] { game });
                AddRr(stats, player.MatchHistoryData?.RrByMatch);
                var row = stats.Matches[0];
                var map = game.MapId != null && _maps.TryGetValue(game.MapId, out var found) ? found.UUID : Guid.Empty;
                var mode = entry.QueueId switch
                {
                    "competitive" => "Ranked", "ggteam" => "Escalation", "hurm" => "Team Deathmatch",
                    "spikerush" => "Spike Rush", "newmap" => "New Map", "onefa" => "Replication",
                    null or "" => "Custom", var queue => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(queue)
                };
                var existing = previous?.Games.FirstOrDefault(g => g.Played == game.Start && g.MapId == map && g.AgentId == me.Agent);
                summaries.Add(game);
                games.Add(new SavedGame(game.Start, mode, map, row.Map, me.Agent, row.AgentName,
                    row.Result, row.Score, row.Kda, row.Acs, row.Headshots, row.Rr ?? existing?.Rr)
                {
                    RoundResults = RoundResults(game.RoundWinners, me.TeamId, game.Teams.Keys),
                    Players = await ScoreboardAsync(game, id, existing).ConfigureAwait(false)
                });
            }
            if (games.Count != history.Count && OfflineHistory.Read() != null) return;
            void Save() => OfflineHistory.Save(id, games.OrderByDescending(g => g.Played).ToList(), fetched);
            Save();
            if (cachedOnly) return;
            // Then the ranks that are still missing, saved after each match.
            for (var i = 0; i < games.Count; i++)
            {
                if (!await LoadRanksAsync(summaries[i], games[i], SavedRanks, active).ConfigureAwait(false)) continue;
                games[i] = games[i] with { Players = await ScoreboardAsync(summaries[i], id, games[i]).ConfigureAwait(false) };
                Save();
            }
        }
        catch (Exception ex)
        {
            Constants.Log.Warning("Could not save recent games: {Message}", ex.Message);
        }
    }

    // Team IDs stay with the players when attack and defence swap at halftime.
    public static string RoundResults(IEnumerable<string> winners, string mine, IEnumerable<string> teams)
    {
        var sides = teams.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (sides.Count != 2 || !sides.Contains(mine)) return "";
        return new string(winners.Select(winner => !sides.Contains(winner) ? '–'
            : string.Equals(winner, mine, StringComparison.OrdinalIgnoreCase) ? 'W' : 'L').ToArray());
    }

    private static async Task<List<SavedPlayer>> ScoreboardAsync(MatchSummary game, Guid you, SavedGame previous)
    {
        var names = game.Players.Where(pair => !pair.Value.Hidden || pair.Key == you)
            .ToDictionary(pair => pair.Key, pair => pair.Value.RiotId ?? CachedName(pair.Key));
        // Only reuse an ID for this exact match and player, and never for a hidden row.
        if (previous != null)
        {
            foreach (var key in names.Keys.ToList())
            {
                var savedKey = SavedPlayer.KeyFor(game.MatchId, key);
                names[key] ??= previous.Players.FirstOrDefault(p => p.MatchPlayerKey == savedKey)?.RiotId;
            }
        }
        var missing = names.Where(pair => string.IsNullOrWhiteSpace(pair.Value)).Select(pair => pair.Key).ToArray();
        if (missing.Length > 0)
        {
            var found = await GetNameServiceGetUsernamesAsync(missing).ConfigureAwait(false);
            foreach (var (key, name) in missing.Zip(found))
                names[key] = name;
        }
        return PlayerRows(game, you, names, true, previous);
    }

    // The card keeps its original summary even when the global cache rolls over.
    private static SavedGame Leaderboard(MatchSummary game, Guid focus, RecentMatch row)
    {
        var player = game.Players[focus];
        var own = focus == Constants.Ppuuid;
        // Names show once a match is over, as in the game. But someone hiding theirs in the match
        // you're in now stays hidden here too, or their old matches would say who they are.
        var hiddenNow = LiveMatch.HiddenNow;
        var names = game.Players.Where(p => p.Key == Constants.Ppuuid || (!p.Value.Hidden && !hiddenNow.Contains(p.Key)))
            .ToDictionary(p => p.Key, p => p.Value.RiotId ?? CachedName(p.Key));
        var map = game.MapId != null && _maps.TryGetValue(game.MapId, out var found) ? found.UUID : Guid.Empty;
        var mode = game.Queue == "competitive" ? "Ranked" : game.Queue;
        return new SavedGame(game.Start, mode, map, row.Map, player.Agent, row.AgentName,
            row.Result, row.Score, row.Kda, row.Acs, row.Headshots, row.Rr)
        {
            TeamLabel = own ? "YOUR TEAM" : "THEIR TEAM",
            RoundResults = RoundResults(game.RoundWinners, player.TeamId, game.Teams.Keys),
            Players = PlayerRows(game, focus, names, own)
        };
    }

    private static List<SavedPlayer> PlayerRows(MatchSummary game, Guid you, Dictionary<Guid, string> names, bool own, SavedGame previous = null)
    {
        var team = game.Players[you].TeamId;
        var solo = game.Players.Values.Select(p => p.TeamId).Distinct().Count() != 2;
        return game.Players.Select(entry =>
        {
            var p = entry.Value;
            var side = solo ? "All players" : p.TeamId != team ? "Opponents" : own ? "Your team" : "Their team";
            return WithRank(new SavedPlayer(p.Agent, _agents.GetValueOrDefault(p.Agent) ?? "Unknown agent",
                entry.Key == you, side, p.Tier, p.Kills, p.Deaths, p.Assists, p.Score,
                p.Rounds, p.Damage, p.Headshots, p.Headshots + p.Bodyshots + p.Legshots)
            {
                RiotId = names.GetValueOrDefault(entry.Key),
                Badge = own ? "YOU" : "SELECTED",
                Performance = game.Performance != null && game.Performance.TryGetValue(entry.Key, out var totals)
                    ? totals : null,
                MatchPlayerKey = SavedPlayer.KeyFor(game.MatchId, entry.Key)
            }, game, entry.Key, previous);
        }).OrderByDescending(p => p.Team != "Opponents")
          .ThenByDescending(p => p.Score / (double)Math.Max(1, p.Rounds))
          .ThenByDescending(p => p.Kills).ToList();
    }

    // Avoid fetching an unrelated mode solely for level or party hints.
    internal static LatestMatchInfo CachedLatest(Guid puuid)
    {
        if (puuid == Guid.Empty)
            return null;
        try
        {
            var history = CachedHistory(puuid);
            if (history is null) return null;
            if (history.Count == 0)
                return new LatestMatchInfo(null, Guid.Empty, default, 0);

            var latest = CachedSummary(history[0].MatchId);
            if (latest is null)
                return null;
            return latest.Players.TryGetValue(puuid, out var line)
                ? new LatestMatchInfo(latest.MatchId, line.PartyId, latest.Start, line.Level)
                : new LatestMatchInfo(null, Guid.Empty, default, 0);
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches.CachedLatest failed: {e}", e);
            return null;
        }
    }

    // Riot limits how often match history can be read. When it says to slow down, no more
    // of that kind of request are made for a while (see RateLimit); whatever is missing is
    // loaded after.
    // One client for all of these requests, so they reuse its connections to Riot instead of
    // opening a new one each.
    // Requests go one at a time, so one Riot never answers mustn't hold up the rest for long.
    private static readonly RestClient Client = new(new RestClientOptions { Timeout = TimeSpan.FromSeconds(15) });

    private static async Task<RestResponse> RequestAsync(string url, Func<bool> active = null, bool first = false)
    {
        if (RateLimit.Holds(url))
            return null;
        var account = Constants.Ppuuid;
        var pacer = url.Contains("/match-details/") ? Details : History;
        return await pacer.RunAsync(async () =>
        {
            var request = new RestRequest(url);
            AddAuthToRequest(request);
            var response = await Client.ExecuteGetAsync(request).ConfigureAwait(false);
            if (RateLimit.Note(response, url)) pacer.BackOff();
            else if (!response.IsSuccessful)
                Constants.Log.Warning("RecentMatches: request failed ({Status}): {Error}",
                    (int)response.StatusCode, response.ErrorMessage);
            return response;
        }, () => account != Constants.Ppuuid || active?.Invoke() == false || RateLimit.Holds(url), first).ConfigureAwait(false);
    }

    // Couldn't load: because Riot is limiting requests (it's loaded again once it stops), or not.
    private static RecentStatsData Failed =>
        RateLimit.Active ? RecentStatsData.Limited : RecentStatsData.Failed;

    // A player's latest matches in any mode, newest first. One page serves both their latest
    // match and, usually, their last 5 in the mode being played, so it's fetched once and
    // shared for a couple of minutes. Null if it couldn't be loaded.
    private const int HistoryPage = 20;
    private static readonly TimeSpan HistoryAge = TimeSpan.FromMinutes(2);

    private sealed record HistoryEntry(string MatchId, string QueueId);

    private static readonly ConcurrentDictionary<
        Guid,
        (DateTime At, Lazy<Task<List<HistoryEntry>>> Fetch)
    > Histories = new();

    // The last game may have finished inside the normal history cache lifetime.
    internal static void ForgetHistory(Guid player) => Histories.TryRemove(player, out _);

    private static Task<List<HistoryEntry>> GetHistoryAsync(Guid puuid)
    {
        if (Histories.Count > 200)
            foreach (var old in Histories.Where(h => DateTime.UtcNow - h.Value.At > HistoryAge))
                Histories.TryRemove(old.Key, out _);

        var entry = Histories.AddOrUpdate(
            puuid,
            _ => NewFetch(),
            (_, old) => Usable(old) ? old : NewFetch()
        );
        return entry.Fetch.Value;

        (DateTime, Lazy<Task<List<HistoryEntry>>>) NewFetch() =>
            (
                DateTime.UtcNow,
                new Lazy<Task<List<HistoryEntry>>>(
                    () => FetchHistoryAsync(puuid, $"startIndex=0&endIndex={HistoryPage}")
                )
            );

        // Still fresh, and not a failure that should be tried again.
        static bool Usable((DateTime At, Lazy<Task<List<HistoryEntry>>> Fetch) old) =>
            DateTime.UtcNow - old.At < HistoryAge
            && !(
                old.Fetch.IsValueCreated
                && old.Fetch.Value.IsCompleted
                && old.Fetch.Value.Result is null
            );
    }

    private static async Task<List<string>> GetModeHistoryAsync(Guid puuid, string queue) =>
        (await FetchHistoryAsync(puuid, $"startIndex=0&endIndex={Count}&queue={queue}")
            .ConfigureAwait(false))
            ?.Select(h => h.MatchId)
            .ToList();

    private static async Task<List<HistoryEntry>> FetchHistoryAsync(Guid puuid, string query)
    {
        try
        {
            var response = await RequestAsync(
                    $"https://pd.{Constants.Region}.a.pvp.net/match-history/v1/history/{puuid}?{query}"
                )
                .ConfigureAwait(false);
            if (response is null || !response.IsSuccessful || string.IsNullOrEmpty(response.Content))
                return null;

            using var doc = JsonDocument.Parse(response.Content);
            return Items(doc.RootElement, "History")
                .Select(h => new HistoryEntry(Str(h, "MatchID"), Str(h, "QueueID")))
                .Where(h => !string.IsNullOrEmpty(h.MatchId))
                .ToList();
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches: match history unreadable: {e}", e);
            return null;
        }
    }

    private static Task<MatchSummary> GetSummaryAsync(string matchId, Func<bool> active = null, bool first = false)
    {
        if (Summaries.Count > 500)
            foreach (var old in Summaries.Where(p => p.Value.IsValueCreated && p.Value.Value.IsCompletedSuccessfully)
                .OrderBy(p => p.Value.Value.Result?.Start).Take(50))
                Summaries.TryRemove(old.Key, out _);
        return ShareAsync(Summaries, matchId, () => FetchSummaryAsync(matchId, active, first), active);
    }

    // One load per key, shared by everyone who asks. A load is dropped when the page that
    // started it is gone (it throws OperationCanceledException): whoever still wants it, say
    // agent select after the lobby, then starts it again instead of getting nothing.
    public static async Task<T> ShareAsync<T>(
        ConcurrentDictionary<string, Lazy<Task<T>>> loads, string key, Func<Task<T>> load, Func<bool> active)
        where T : class
    {
        while (true)
        {
            var shared = loads.GetOrAdd(key, _ => new Lazy<Task<T>>(load));
            try
            {
                return await shared.Value.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                loads.TryRemove(KeyValuePair.Create(key, shared));
                if (active?.Invoke() == false)
                    return null;
            }
        }
    }

    private static async Task<MatchSummary> FetchSummaryAsync(string matchId, Func<bool> active, bool first)
    {
        // Details are large; only the summary is kept.
        try
        {
            var response = await RequestAsync(
                    $"https://pd.{Constants.Region}.a.pvp.net/match-details/v1/matches/{matchId}", active, first
                )
                .ConfigureAwait(false);
            if (response is not null && response.IsSuccessful && !string.IsNullOrEmpty(response.Content))
                return ParseSummary(matchId, response.Content);
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches: match details unreadable: {e}", e);
        }
        if (active?.Invoke() == false)
            throw new OperationCanceledException();
        Summaries.TryRemove(matchId, out _); // try again next time
        return null;
    }

    private static int Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object
        && e.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.Number
            ? v.GetInt32()
            : 0;

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object
        && e.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static Guid GuidOf(JsonElement e, string name) =>
        Guid.TryParse(Str(e, name), out var g) ? g : Guid.Empty;

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object
        && e.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray()
            : Enumerable.Empty<JsonElement>();

    // Parse match totals once for the cards and offline scoreboard.
    public static RecentMatch ParseCard(Guid player, string matchId, string json) =>
        Build(player, new[] { ParseSummary(matchId, json) }).Matches.Single();

    private static MatchSummary ParseSummary(string matchId, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var info = root.TryGetProperty("matchInfo", out var mi) ? mi : default;
        var startMillis =
            info.ValueKind == JsonValueKind.Object
            && info.TryGetProperty("gameStartMillis", out var s)
            && s.ValueKind == JsonValueKind.Number
                ? s.GetInt64()
                : 0;

        var shots = new Dictionary<Guid, (int Head, int Body, int Leg, int Damage)>();
        foreach (var round in Items(root, "roundResults"))
        foreach (var stats in Items(round, "playerStats"))
        {
            var subject = GuidOf(stats, "subject");
            shots.TryGetValue(subject, out var total);
            foreach (var hit in Items(stats, "damage"))
                total = (
                    total.Head + Int(hit, "headshots"),
                    total.Body + Int(hit, "bodyshots"),
                    total.Leg + Int(hit, "legshots"),
                    total.Damage + Int(hit, "damage")
                );
            shots[subject] = total;
        }

        var players = new Dictionary<Guid, PlayerLine>();
        foreach (var p in Items(root, "players"))
        {
            var subject = GuidOf(p, "subject");
            if (subject == Guid.Empty)
                continue;
            var stats = p.TryGetProperty("stats", out var st) ? st : default;
            shots.TryGetValue(subject, out var hits);
            players[subject] = new PlayerLine(
                GuidOf(p, "characterId"),
                Str(p, "teamId"),
                GuidOf(p, "partyId"),
                Int(stats, "kills"),
                Int(stats, "deaths"),
                Int(stats, "assists"),
                Int(stats, "score"),
                Int(stats, "roundsPlayed"),
                hits.Head,
                hits.Body,
                hits.Leg,
                Int(p, "accountLevel"),
                Int(p, "competitiveTier"),
                hits.Damage,
                p.TryGetProperty("incognito", out var hidden) && hidden.ValueKind == JsonValueKind.True,
                Str(p, "gameName") is { Length: > 0 } name && Str(p, "tagLine") is { Length: > 0 } tag ? name + "#" + tag : null
            );
        }

        var teams = new Dictionary<string, TeamLine>();
        foreach (var t in Items(root, "teams"))
        {
            var id = Str(t, "teamId");
            if (id is null)
                continue;
            var won = t.TryGetProperty("won", out var w) && w.ValueKind == JsonValueKind.True;
            teams[id] = new TeamLine(won, Int(t, "roundsWon"));
        }

        var queue = Str(info, "queueID") ?? Str(info, "queueId") ?? "Custom";
        // A remade match doesn't count in the act's games, so it isn't rated either.
        var remade = Str(info, "completionState")?.Contains("Remade", StringComparison.OrdinalIgnoreCase) == true;
        return new MatchSummary(
            matchId,
            Str(info, "mapId"),
            queue,
            DateTimeOffset.FromUnixTimeMilliseconds(startMillis),
            players,
            teams,
            GuidOf(info, "seasonId"),
            WawpScore.SupportsMatch(queue) && !remade ? RoundPerformance(root) : null,
            Items(root, "roundResults").OrderBy(r => Int(r, "roundNum"))
                .Select(r => Str(r, "winningTeam")).ToArray()
        );
    }

    private static Dictionary<string, ValMap> _maps;
    private static Dictionary<Guid, string> _agents;

    // Agent icons show small in the cards, 50 at a time: each agent's is decoded once, at about
    // that size, and shared by every card instead of each loading the full image.
    private static readonly ConcurrentDictionary<Guid, ImageSource> AgentIcons = new();

    internal static object Portrait(Uri source)
    {
        if (source is { IsAbsoluteUri: true, IsFile: true }
            && Path.GetFileName(Path.GetDirectoryName(source.LocalPath)) == "agentsimg"
            && Guid.TryParse(Path.GetFileNameWithoutExtension(source.LocalPath), out var agent))
            return AgentIcon(agent);
        return source;
    }

    internal static ImageSource AgentIcon(Guid agent)
    {
        if (AgentIcons.TryGetValue(agent, out var icon))
            return icon;
        var path = Constants.LocalAppDataPath + $"\\ValAPI\\agentsimg\\{agent}.png";
        if (!File.Exists(path))
            return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = 96;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return AgentIcons.GetOrAdd(agent, image);
        }
        catch (Exception e)
        {
            Constants.Log.Warning("RecentMatches: agent icon unreadable: {e}", e.Message);
            return null;
        }
    }

    private static void LoadNames()
    {
        try
        {
            _maps ??= new Dictionary<string, ValMap>(
                JsonSerializer.Deserialize<Dictionary<string, ValMap>>(
                    File.ReadAllText(Constants.LocalAppDataPath + "\\ValAPI\\maps.json")
                ) ?? new(),
                StringComparer.OrdinalIgnoreCase
            );
            _agents ??=
                JsonSerializer.Deserialize<Dictionary<Guid, string>>(
                    File.ReadAllText(Constants.LocalAppDataPath + "\\ValAPI\\agents.json")
                ) ?? new();
        }
        catch (Exception e)
        {
            Constants.Log.Warning("RecentMatches: map or agent names unavailable: {e}", e.Message);
            _maps ??= new Dictionary<string, ValMap>();
            _agents ??= new Dictionary<Guid, string>();
        }
    }

    // How long ago a match was played, e.g. "3h ago" or "2d ago".
    public static string Ago(DateTimeOffset start)
    {
        if (start == default)
            return "";
        var since = DateTimeOffset.UtcNow - start;
        return since.TotalMinutes < 60 ? $"{Math.Max(1, (int)since.TotalMinutes)}m ago"
            : since.TotalHours < 24 ? $"{(int)since.TotalHours}h ago"
            : $"{(int)since.TotalDays}d ago";
    }

    private static RecentStatsData Build(Guid puuid, IEnumerable<MatchSummary> matches)
    {
        LoadNames();
        var games = matches.OrderByDescending(m => m.Start).Take(Count).ToList();
        if (games.Count == 0)
            return new RecentStatsData { Status = "No matches in this mode", Complete = true };

        var list = new List<RecentMatch>();
        int kills = 0, deaths = 0, score = 0, rounds = 0, head = 0, body = 0, leg = 0;
        int wins = 0, losses = 0;
        foreach (var game in games)
        {
            var me = game.Players[puuid];
            kills += me.Kills;
            deaths += me.Deaths;
            score += me.Score;
            rounds += me.Rounds;
            head += me.Headshots;
            body += me.Bodyshots;
            leg += me.Legshots;

            game.Teams.TryGetValue(me.TeamId ?? "", out var team);
            var otherRounds = game.Teams
                .Where(t => t.Key != me.TeamId)
                .Select(t => t.Value.RoundsWon)
                .DefaultIfEmpty(0)
                .Max();
            var won = team?.Won == true;
            var lost = team is not null && !won && game.Teams.Values.Any(t => t.Won);
            if (won)
                wins++;
            else if (lost)
                losses++;

            var map =
                game.MapId is not null && _maps.TryGetValue(game.MapId, out var m) ? m.Name : "";
            var agent = _agents.TryGetValue(me.Agent, out var a) ? a : "";
            var result = won ? "Win" : lost ? "Loss" : "Draw";
            var parts = new List<string>();
            if (map != "")
                parts.Add(map);
            parts.Add(team is null ? result : $"{result} {team.RoundsWon}-{otherRounds}");
            parts.Add($"{agent} {me.Kills}/{me.Deaths}/{me.Assists}".Trim());
            if (me.Rounds > 0)
                parts.Add($"ACS {me.Score / me.Rounds}");
            var shots = me.Headshots + me.Bodyshots + me.Legshots;
            if (shots > 0)
                parts.Add($"HS {100 * me.Headshots / shots}%");

            list.Add(
                new RecentMatch
                {
                    MatchId = game.MatchId,
                    BoardFactory = row => Leaderboard(game, puuid, row),
                    RankLoader = (active, loaded) => LoadRanksAsync(game, null, BoardRanks, active, loaded),
                    AgentImage = AgentIcon(me.Agent),
                    Kda = $"{me.Kills}/{me.Deaths}/{me.Assists}",
                    ResultColour = won ? "#21E6E6" : lost ? "#FF5470" : "#5C606B",
                    ResultLetter = won ? "W" : lost ? "L" : "D",
                    AgentName = agent,
                    Map = map,
                    Result = result,
                    Score = team is null ? "" : $"{team.RoundsWon}-{otherRounds}",
                    Acs = me.Rounds > 0 ? (me.Score / me.Rounds).ToString(CultureInfo.InvariantCulture) : "-",
                    Headshots = shots > 0 ? $"{100 * me.Headshots / shots}%" : "-",
                    When = Ago(game.Start),
                    Tooltip = string.Join(" · ", parts)
                }
            );
        }

        var allShots = head + body + leg;
        var kd = kills / (double)Math.Max(1, deaths);
        return new RecentStatsData
        {
            Matches = list,
            Kd = kd.ToString("0.00", CultureInfo.InvariantCulture),
            Acs = rounds > 0 ? (score / rounds).ToString(CultureInfo.InvariantCulture) : "-",
            Headshots = allShots > 0 ? $"{100 * head / allShots}%" : "-",
            Record = $"{wins}W {losses}L",
            KdValue = kd,
            HeadshotPercent = allShots > 0 ? 100 * head / allShots : null,
            Complete = true
        };
    }

    // Which of the given players were in one of your recent matches, with you or against you.
    // Both your match history and theirs list such a match, so it uses only the histories the
    // cards already loaded, and details of at most a few matches to tell which side they were
    // on. Players missing from the result weren't found (or their history isn't loaded yet).
    // The caller leaves out players who hide their name, so this never tells you that a
    // hidden player is one you met before.
    public static async Task<Dictionary<Guid, PlayedBeforeInfo>> PlayedBeforeAsync(
        Guid me,
        IEnumerable<Guid> others
    )
    {
        var found = new Dictionary<Guid, PlayedBeforeInfo>();
        try
        {
            var mine = CachedHistory(me);
            if (mine is null || mine.Count == 0)
                return found;
            var myIndex = new Dictionary<string, int>();
            for (var i = 0; i < mine.Count; i++)
                myIndex.TryAdd(mine[i].MatchId, i);

            var detailsLeft = MaxPlayedBeforeDetails;
            foreach (var other in others)
            {
                var theirs = CachedHistory(other);
                if (theirs is null)
                    continue;
                var shared = theirs
                    .Where(h => myIndex.ContainsKey(h.MatchId))
                    .Select(h => myIndex[h.MatchId])
                    .Distinct()
                    .OrderBy(i => i)
                    .ToList();
                if (shared.Count == 0)
                {
                    found[other] = null;
                    continue;
                }
                var latest = mine[shared[0]].MatchId;
                var summary = CachedSummary(latest);
                if (summary is null && detailsLeft > 0)
                {
                    detailsLeft--;
                    summary = await GetSummaryAsync(latest).ConfigureAwait(false);
                }
                found[other] = DescribePlayedBefore(me, other, shared[0] + 1, shared.Count, summary);
            }
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches.PlayedBeforeAsync failed: {e}", e);
        }
        return found;
    }

    private const int MaxPlayedBeforeDetails = 1;

    // Matches fetched to look for parties, while the last 5 load and again after. Most are
    // among those 5 anyway, so this mostly changes the order they load in, not how many.
    public const int PartyDetails = 4;

    // The match histories the cards and the party check both use.
    public static Task LoadHistoriesAsync(IEnumerable<Player> players) =>
        Task.WhenAll(players.Where(p => p?.PlayerUiData is not null).Select(p => GetHistoryAsync(p.PlayerUiData.Puuid)));

    // Riot shows nobody's party during a match except yours and your friends', so, as the
    // Tracker Network's overlay does, parties are found in match history: teammates who were in
    // the same party in a match both of their recent histories list (their last HistoryPage)
    // very likely queued together again. Only matches two or more teammates share are looked
    // at, newest first. Returns whether any player was put in a party.
    public static async Task<bool> FindPartiesAsync(IReadOnlyList<Player> players, Func<bool> active = null, bool first = false)
    {
        try
        {
            var histories = new Dictionary<Guid, List<string>>();
            foreach (var player in players.Where(p => p?.PlayerUiData is not null))
            {
                var history = CachedHistory(player.PlayerUiData.Puuid);
                if (history is not null)
                    histories[player.PlayerUiData.Puuid] = history.Select(e => e.MatchId).ToList();
            }

            var parties = new Dictionary<string, Dictionary<Guid, Guid>>();
            void Use(MatchSummary summary)
            {
                if (summary is not null)
                    parties[summary.MatchId] = summary.Players.ToDictionary(p => p.Key, p => p.Value.PartyId);
            }

            // What's loaded already costs nothing, and can make fetching the rest pointless.
            var shared = SharedMatches(players, histories);
            foreach (var matchId in shared)
                Use(CachedSummary(matchId));
            var fetchesLeft = PartyDetails;
            foreach (var matchId in shared.Where(id => !parties.ContainsKey(id)).ToList())
            {
                if (fetchesLeft <= 0 || RateLimit.Active || active?.Invoke() == false)
                    break;
                if (!CouldLink(players, histories, parties, matchId))
                    continue;
                fetchesLeft--;
                Use(await GetSummaryAsync(matchId, active, first).ConfigureAwait(false));
            }
            return active?.Invoke() != false && LinkParties(players, histories, parties);
        }
        catch (Exception e)
        {
            Constants.Log.Error("RecentMatches.FindPartiesAsync failed: {e}", e);
            return false;
        }
    }

    // The matches that two or more players on the same team both list, newest first.
    public static List<string> SharedMatches(
        IReadOnlyList<Player> players,
        IReadOnlyDictionary<Guid, List<string>> histories
    )
    {
        var newest = new Dictionary<string, int>();
        foreach (var team in players.Where(p => p?.PlayerUiData is not null).GroupBy(p => p.TeamId))
        {
            var seen = new Dictionary<string, (int Count, int Index)>();
            foreach (var player in team)
            {
                if (!histories.TryGetValue(player.PlayerUiData.Puuid, out var history))
                    continue;
                for (var i = 0; i < history.Count; i++)
                {
                    var had = seen.GetValueOrDefault(history[i], (Count: 0, Index: int.MaxValue));
                    seen[history[i]] = (had.Count + 1, Math.Min(had.Index, i));
                }
            }
            foreach (var (id, (count, index)) in seen)
                if (count > 1)
                    newest[id] = Math.Min(newest.GetValueOrDefault(id, int.MaxValue), index);
        }
        return newest.OrderBy(m => m.Value).Select(m => m.Key).ToList();
    }

    // Whether a shared match could tell anything new: teammates in it aren't all in one party by
    // the matches loaded so far, and at least one has no known party yet.
    public static bool CouldLink(
        IReadOnlyList<Player> players,
        IReadOnlyDictionary<Guid, List<string>> histories,
        IReadOnlyDictionary<string, Dictionary<Guid, Guid>> parties,
        string matchId
    ) =>
        players.Where(p => p?.PlayerUiData is not null).GroupBy(p => p.TeamId).Any(team =>
        {
            var (groupOf, _) = PartyGroups(team.ToList(), histories, parties);
            var shared = team
                .Where(p => histories.TryGetValue(p.PlayerUiData.Puuid, out var h) && h.Contains(matchId))
                .ToList();
            return shared.Any(p => p.PlayerUiData.PartyUuid == Guid.Empty)
                && shared.Select(p => groupOf[p.PlayerUiData.Puuid]).Distinct().Count() > 1;
        });

    // Which of a team's players were in one party in any of the given matches: each player's
    // group, and a party ID they were seen in.
    private static (Dictionary<Guid, Guid> GroupOf, Dictionary<Guid, Guid> Evidence) PartyGroups(
        List<Player> members,
        IReadOnlyDictionary<Guid, List<string>> histories,
        IReadOnlyDictionary<string, Dictionary<Guid, Guid>> parties
    )
    {
        var root = members.ToDictionary(p => p.PlayerUiData.Puuid, p => p.PlayerUiData.Puuid);
        var evidence = new Dictionary<Guid, Guid>();
        Guid Find(Guid id) => root[id] == id ? id : root[id] = Find(root[id]);

        foreach (var (matchId, partyOf) in parties)
        {
            var together = members
                .Where(
                    p =>
                        histories.TryGetValue(p.PlayerUiData.Puuid, out var h)
                        && h.Contains(matchId)
                        && partyOf.TryGetValue(p.PlayerUiData.Puuid, out var party)
                        && party != Guid.Empty
                )
                .GroupBy(p => partyOf[p.PlayerUiData.Puuid])
                .Where(g => g.Count() > 1);
            foreach (var group in together)
            {
                var first = group.First().PlayerUiData.Puuid;
                foreach (var other in group.Skip(1))
                    root[Find(other.PlayerUiData.Puuid)] = Find(first);
                foreach (var player in group)
                    evidence.TryAdd(player.PlayerUiData.Puuid, group.Key);
            }
        }
        return (root.Keys.ToList().ToDictionary(id => id, Find), evidence);
    }

    // Puts teammates who were in the same party in any of the given matches (match id to each
    // player's party in it) in one party now. A player whose party is already known (from your
    // party or a friend's presence) keeps it, and the others join it. Returns whether any changed.
    public static bool LinkParties(
        IReadOnlyList<Player> players,
        IReadOnlyDictionary<Guid, List<string>> histories,
        IReadOnlyDictionary<string, Dictionary<Guid, Guid>> parties
    )
    {
        var changed = false;
        foreach (var team in players.Where(p => p?.PlayerUiData is not null).GroupBy(p => p.TeamId))
        {
            var members = team.ToList();
            var (groupOf, evidence) = PartyGroups(members, histories, parties);
            foreach (var party in members.GroupBy(p => groupOf[p.PlayerUiData.Puuid]).Where(g => g.Count() > 1))
            {
                var known = party.Select(p => p.PlayerUiData.PartyUuid).FirstOrDefault(id => id != Guid.Empty);
                var partyId = known != Guid.Empty ? known : evidence.GetValueOrDefault(party.Key, party.Key);
                foreach (var player in party.Where(p => p.PlayerUiData.PartyUuid == Guid.Empty))
                {
                    player.PlayerUiData.PartyUuid = partyId;
                    changed = true;
                }
            }
        }
        return changed;
    }

    private static List<HistoryEntry> CachedHistory(Guid puuid) =>
        Histories.TryGetValue(puuid, out var entry)
        && entry.Fetch.IsValueCreated
        && entry.Fetch.Value.IsCompletedSuccessfully
            ? entry.Fetch.Value.Result
            : null;

    private static MatchSummary CachedSummary(string matchId) =>
        Summaries.TryGetValue(matchId, out var lazy)
        && lazy.IsValueCreated
        && lazy.Value.IsCompletedSuccessfully
            ? lazy.Value.Result
            : null;

    private static PlayedBeforeInfo DescribePlayedBefore(
        Guid me,
        Guid other,
        int matchesAgo,
        int sharedCount,
        MatchSummary summary
    )
    {
        var when = matchesAgo == 1 ? "in your last match" : $"{matchesAgo} matches ago";
        var more = sharedCount > 1 ? $" · in {sharedCount} of your last {HistoryPage} matches" : "";
        if (
            summary is null
            || !summary.Players.TryGetValue(me, out var you)
            || !summary.Players.TryGetValue(other, out var them)
        )
            return new PlayedBeforeInfo($"In one of your recent matches, {when}{more}", PlayedBeforeSide.Unknown);

        LoadNames();
        var agent = _agents.TryGetValue(them.Agent, out var name) ? name + " " : "";
        var line = $"{agent}{them.Kills}/{them.Deaths}/{them.Assists}";
        summary.Teams.TryGetValue(you.TeamId ?? "", out var yourTeam);
        var outcome =
            yourTeam is null ? ""
            : yourTeam.Won ? " · you won"
            : summary.Teams.Values.Any(t => t.Won) ? " · you lost"
            : " · draw";
        return you.TeamId is not null && you.TeamId == them.TeamId
            ? new PlayedBeforeInfo($"On your team {when} ({line}){outcome}{more}", PlayedBeforeSide.WithYou)
            : new PlayedBeforeInfo($"Played against you {when} ({line}){outcome}{more}", PlayedBeforeSide.AgainstYou);
    }

    // Presences only show the parties of some players (your friends, for example). Players
    // with no party known who were in the same party in their latest match, a recent one, and
    // are on the same team again almost certainly queued together. A party keeps its id from
    // match to match, so their latest matches needn't be the same one: one of a trio may have
    // played a match without the others since. Returns whether any changed.
    public static bool InferParties(IReadOnlyList<Player> players)
    {
        var changed = false;
        var groups = players
            .Where(
                p =>
                    p?.PlayerUiData is not null
                    && p.LatestMatch?.MatchId is not null
                    && p.LatestMatch.PartyId != Guid.Empty
                    && DateTimeOffset.UtcNow - p.LatestMatch.Start < PartyMatchWindow
            )
            .GroupBy(p => (p.TeamId, p.LatestMatch.PartyId))
            .Where(g => g.Count() > 1);

        foreach (var group in groups)
        {
            var known = group
                .Select(p => p.PlayerUiData.PartyUuid)
                .FirstOrDefault(id => id != Guid.Empty);
            var partyId = known != Guid.Empty ? known : group.Key.PartyId;
            foreach (var player in group.Where(p => p.PlayerUiData.PartyUuid == Guid.Empty))
            {
                player.PlayerUiData.PartyUuid = partyId;
                changed = true;
            }
        }
        return changed;
    }
}
