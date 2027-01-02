using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows;
using RestSharp;
using RestSharp.Serializers.Json;
using WAWP.Objects;
using WAWP.Properties;
using static WAWP.Helpers.Login;

namespace WAWP.Helpers;

public class LiveMatch
{
    public delegate void UpdateProgress(int percentage);

    public MatchDetails MatchInfo { get; } = new();
    public static Guid Matchid { get; private set; }
    private static Guid Partyid { get; set; }
    private static string Stage { get; set; }
    public string QueueId { get; set; }
    public string Status { get; set; }

    // Every player's account level, including those who hide it in game. A level of 0 means
    // Riot didn't send one, so it shows as "-".
    public static string LevelText(int level) =>
        level > 0 ? level.ToString(CultureInfo.InvariantCulture) : "-";

    // Modes with attackers and defenders, by a name in their game mode path: Standard (ranked,
    // unrated, Premier) and Spike Rush have "Bomb", Swiftplay "SwiftPlay", Replication
    // "OneForAll" and All Random One Site "AROS".
    private static readonly string[] ModesWithSides = { "Bomb", "SwiftPlay", "OneForAll", "AROS" };

    // Which side your team starts on. In modes with a spike, Red attacks first and Blue defends.
    // Returns "" for modes without sides (Deathmatch, Team Deathmatch, Escalation, Snowball Fight).
    public static string StartingSide(string teamId, string mode, string queueId)
    {
        var spikeMode =
            string.IsNullOrEmpty(mode)
            || queueId == "swiftplay"
            || ModesWithSides.Any(name => mode.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (!spikeMode || queueId is "deathmatch" or "hurm" or "ggteam" or "snowball")
            return "";
        return teamId switch
        {
            "Red" => "Attacking",
            "Blue" => "Defending",
            _ => ""
        };
    }

    // True while the last lookup found the match still in agent select.
    public static bool InAgentSelect => Stage == "pre";

    // Whether agent select has ended and the match itself (from the loading screen on) exists.
    public static async Task<bool> HasMatchStartedAsync()
    {
        var url = $"https://glz-{Constants.Shard}-1.{Constants.Region}.a.pvp.net/core-game/v1/players/{Constants.Ppuuid}";
        if (RateLimit.Holds(url))
            return false;
        var client = new RestClient(url);
        var request = new RestRequest();
        request.AddHeader("X-Riot-Entitlements-JWT", Constants.EntitlementToken);
        request.AddHeader("Authorization", $"Bearer {Constants.AccessToken}");
        request.AddHeader("X-Riot-ClientPlatform", Constants.Platform);
        request.AddHeader("X-Riot-ClientVersion", Constants.Version);
        var response = await client.ExecuteGetAsync(request).ConfigureAwait(false);
        RateLimit.Note(response, url);
        return response.IsSuccessful;
    }

    public enum AgentSelectChange
    {
        None, // still in the same agent select, or the check failed
        Started, // agent select ended and the match is loading
        NewAgentSelect, // the last one was dodged and a new match was found
        Ended // agent select ended without a match (dodged), back in the menus or the queue
    }

    // What happened to the agent select that was last loaded.
    public static async Task<AgentSelectChange> CheckAgentSelectAsync()
    {
        if (await HasMatchStartedAsync().ConfigureAwait(false))
            return AgentSelectChange.Started;

        // While Riot limits agent select requests, nothing is asked: nothing can be said.
        var url = $"https://glz-{Constants.Shard}-1.{Constants.Region}.a.pvp.net/pregame/v1/players/{Constants.Ppuuid}";
        if (RateLimit.Holds(url))
            return AgentSelectChange.None;
        var client = new RestClient(url);
        var request = new RestRequest();
        request.AddHeader("X-Riot-Entitlements-JWT", Constants.EntitlementToken);
        request.AddHeader("Authorization", $"Bearer {Constants.AccessToken}");
        request.AddHeader("X-Riot-ClientPlatform", Constants.Platform);
        request.AddHeader("X-Riot-ClientVersion", Constants.Version);
        var response = await client.ExecuteGetAsync<MatchIDResponse>(request).ConfigureAwait(false);
        if (RateLimit.Note(response, url))
            return AgentSelectChange.None;
        if (response.IsSuccessful && response.Data is not null)
            return response.Data.MatchId == Matchid
                ? AgentSelectChange.None
                : AgentSelectChange.NewAgentSelect;
        // Only a clear "not in agent select" counts; a network error says nothing.
        return response.StatusCode == System.Net.HttpStatusCode.NotFound
            ? AgentSelectChange.Ended
            : AgentSelectChange.None;
    }

    public async Task<bool> CheckAndSetPartyIdAsync()
    {
        var client = new RestClient(
            $"https://glz-{Constants.Shard}-1.{Constants.Region}.a.pvp.net/parties/v1/players/{Constants.Ppuuid}"
        );
        var request = new RestRequest();
        request.AddHeader("X-Riot-Entitlements-JWT", Constants.EntitlementToken);
        request.AddHeader("Authorization", $"Bearer {Constants.AccessToken}");
        request.AddHeader("X-Riot-ClientPlatform", Constants.Platform);
        request.AddHeader("X-Riot-ClientVersion", Constants.Version);
        var response = await client.ExecuteGetAsync<PartyIdResponse>(request).ConfigureAwait(false);
        if (!response.IsSuccessful)
            return false;
        Partyid = response.Data.CurrentPartyId;
        return true;
    }

    public static async Task<bool> LiveMatchChecksAsync(Checks.DetectedMatch detected = null)
    {
        if (!await Checks.CheckLocalAsync().ConfigureAwait(false))
            return false;
        if (!await FollowSignedInAccountAsync().ConfigureAwait(false))
            return false;
        if (detected?.IsFresh(Constants.Ppuuid, Environment.TickCount64) != true)
            detected = await Checks.FindMatchAsync().ConfigureAwait(false);
        if (detected == null) return false;
        Matchid = detected.Id;
        Stage = detected.Pregame ? "pre" : "core";
        return true;
    }

    public enum MatchCheck
    {
        Same, // still the match that's shown, at the same stage
        Changed, // a different match, or agent select became the match
        Gone, // no match any more
        Unknown // the check failed: nothing can be said
    }

    // Whether the match that's shown is still being played, without loading any of it again:
    // what's shown can't change during a match, so a refresh only needs to know this. One small
    // request (two when the match isn't found, to tell agent select from none).
    public static async Task<MatchCheck> CheckSameMatchAsync()
    {
        try
        {
            if (!await Checks.CheckLocalAsync().ConfigureAwait(false))
                return MatchCheck.Gone;
            if (!await FollowSignedInAccountAsync().ConfigureAwait(false))
                return MatchCheck.Unknown;
            foreach (var (stage, path) in new[] { ("core", "core-game"), ("pre", "pregame") })
            {
                var url = $"https://glz-{Constants.Shard}-1.{Constants.Region}.a.pvp.net/{path}/v1/players/{Constants.Ppuuid}";
                if (RateLimit.Holds(url))
                    return MatchCheck.Unknown;
                var client = new RestClient(url);
                var request = new RestRequest();
                AddAuthToRequest(request);
                var response = await client.ExecuteGetAsync<MatchIDResponse>(request).ConfigureAwait(false);
                if (RateLimit.Note(response, url))
                    return MatchCheck.Unknown;
                if (response.IsSuccessful && response.Data is not null)
                    return response.Data.MatchId == Matchid && stage == Stage ? MatchCheck.Same : MatchCheck.Changed;
                if (response.StatusCode != System.Net.HttpStatusCode.NotFound)
                    return MatchCheck.Unknown;
            }
            return MatchCheck.Gone;
        }
        catch (Exception e)
        {
            Constants.Log.Warning("CheckSameMatchAsync failed: {Message}", e.Message);
            return MatchCheck.Unknown;
        }
    }

    // Your team as loaded during agent select, by player. When the match starts, their ranks and
    // names are taken from here rather than asked for again: only the enemy team is new.
    private static Dictionary<Guid, Player> _agentSelectTeam = new();
    private static DateTime _agentSelectAt;

    // Agent select lasts under two minutes; one loaded longer ago than this wasn't for this match.
    private static readonly TimeSpan AgentSelectKept = TimeSpan.FromMinutes(8);

    public static bool WasInAgentSelect(Guid puuid) => AgentSelectTeam().ContainsKey(puuid);

    private static Dictionary<Guid, Player> AgentSelectTeam() =>
        DateTime.UtcNow - _agentSelectAt < AgentSelectKept ? _agentSelectTeam : new Dictionary<Guid, Player>();

    // The match ended: its agent select is no use to the next.
    public static void ForgetAgentSelect()
    {
        _agentSelectTeam = new Dictionary<Guid, Player>();
        ForgetHidden();
    }

    // The players who hide their name in the match you're in now. Empty when you're in none.
    public static IReadOnlySet<Guid> HiddenNow { get; private set; } = new HashSet<Guid>();

    public static void ForgetHidden() => HiddenNow = new HashSet<Guid>();

    public static void NoteHidden(IEnumerable<Player> players) =>
        HiddenNow = players
            .Where(p => p?.PlayerUiData is not null && p.IgnData?.Hidden == true)
            .Select(p => p.PlayerUiData.Puuid)
            .ToHashSet();

    // The game is signed in to another account: nothing loaded so far is theirs.
    public static void ForgetAccount()
    {
        Matchid = Guid.Empty;
        Partyid = Guid.Empty;
        Stage = null;
        ForgetAgentSelect();
    }

    private static async Task<LiveMatchResponse> GetLiveMatchDetailsAsync()
    {
        var url = $"https://glz-{Constants.Shard}-1.{Constants.Region}.a.pvp.net/core-game/v1/matches/{Matchid}";
        if (RateLimit.Holds(url))
            return null;
        RestClient client = new(url);
        RestRequest request = new();
        request.AddHeader("X-Riot-Entitlements-JWT", Constants.EntitlementToken);
        request.AddHeader("Authorization", $"Bearer {Constants.AccessToken}");
        request.AddHeader("X-Riot-ClientPlatform", Constants.Platform);
        request.AddHeader("X-Riot-ClientVersion", Constants.Version);
        var response = await client
            .ExecuteGetAsync<LiveMatchResponse>(request)
            .ConfigureAwait(false);
        if (RateLimit.Note(response, url))
            return null;
        if (response.IsSuccessful)
            return response.Data;
        Constants.Log.Error(
            "GetLiveMatchDetailsAsync() failed. Response: {Response}",
            response.ErrorException
        );
        return null;
    }

    private static async Task<PreMatchResponse> GetPreMatchDetailsAsync()
    {
        var url = $"https://glz-{Constants.Shard}-1.{Constants.Region}.a.pvp.net/pregame/v1/matches/{Matchid}";
        if (RateLimit.Holds(url))
            return null;
        using RestClient client = new(url);
        RestRequest request = new();
        request.AddHeader("X-Riot-Entitlements-JWT", Constants.EntitlementToken);
        request.AddHeader("Authorization", $"Bearer {Constants.AccessToken}");
        request.AddHeader("X-Riot-ClientPlatform", Constants.Platform);
        request.AddHeader("X-Riot-ClientVersion", Constants.Version);
        var response = await client
            .ExecuteGetAsync<PreMatchResponse>(request)
            .ConfigureAwait(false);
        if (RateLimit.Note(response, url))
            return null;
        if (response.IsSuccessful)
            return response.Data;
        Constants.Log.Error(
            "GetPreMatchDetailsAsync() failed. Response: {Response}",
            response.ErrorException
        );
        return null;
    }

    private static async Task<PartyResponse> GetPartyDetailsAsync()
    {
        RestClient client =
            new(
                $"https://glz-{Constants.Shard}-1.{Constants.Region}.a.pvp.net/parties/v1/parties/{Partyid}"
            );
        RestRequest request = new();
        request.AddHeader("X-Riot-Entitlements-JWT", Constants.EntitlementToken);
        request.AddHeader("Authorization", $"Bearer {Constants.AccessToken}");
        request.AddHeader("X-Riot-ClientPlatform", Constants.Platform);
        request.AddHeader("X-Riot-ClientVersion", Constants.Version);
        var response = await client.ExecuteGetAsync<PartyResponse>(request).ConfigureAwait(false);
        if (response.IsSuccessful)
            return response.Data;
        Constants.Log.Error(
            "GetPartyDetailsAsync() failed. Response: {Response}",
            response.ErrorException
        );
        return null;
    }

    // The agent a player in agent select has hovered or locked in; null before they pick.
    private static async Task<AgentPick> PickOfAsync(RiotPrePlayer player)
    {
        if (!Guid.TryParse(player?.CharacterIdText, out var agent) || agent == Guid.Empty)
            return null;
        var info = await GetAgentInfoAsync(agent).ConfigureAwait(false);
        return new AgentPick(
            info.Image,
            info.Name ?? "",
            string.Equals(player.CharacterSelectionState, "locked", StringComparison.OrdinalIgnoreCase)
        );
    }

    // Your team's agent picks in the agent select that's on, by player, and its map: one small
    // request, so agent select can be followed live while it lasts. Null if it couldn't be read.
    public static async Task<AgentSelectScan> ScanAgentSelectAsync()
    {
        if (Stage != "pre")
            return null;
        var match = await GetPreMatchDetailsAsync().ConfigureAwait(false);
        if (match?.AllyTeam?.Players is null)
            return null;
        var picks = new Dictionary<Guid, AgentPick>();
        foreach (var player in match.AllyTeam.Players)
            picks[player.Subject] = await PickOfAsync(player).ConfigureAwait(false);
        return new AgentSelectScan(picks, match.MapId, PickDeadline(match));
    }

    public sealed record AgentSelectScan(Dictionary<Guid, AgentPick> Picks, string MapPath, long? Deadline);

    public long? InitialPickDeadline { get; private set; }

    private static long? PickDeadline(PreMatchResponse match)
    {
        var ns = match.PhaseTimeRemainingNs > 0 ? match.PhaseTimeRemainingNs : match.StepTimeRemainingNs;
        return ns > 0 ? Environment.TickCount64 + ns / 1_000_000 : null;
    }

    // The map agent select or the match was loaded with, e.g. "/Game/Maps/Ascent/Ascent".
    private string _mapPath;

    // Shows a map from its path, as agent select, the match and presences give it. False if
    // there's none or it isn't a known map.
    public static async Task<bool> ShowMapAsync(MatchDetails info, string mapPath)
    {
        if (info is null || string.IsNullOrEmpty(mapPath))
            return false;
        try
        {
            var maps = new Dictionary<string, ValMap>(
                JsonSerializer.Deserialize<Dictionary<string, ValMap>>(
                    await File.ReadAllTextAsync(Constants.LocalAppDataPath + "\\ValAPI\\maps.json")
                        .ConfigureAwait(false)
                ) ?? new Dictionary<string, ValMap>(),
                StringComparer.OrdinalIgnoreCase
            );
            if (!maps.TryGetValue(mapPath, out var map))
                return false;
            if (info.Map == map.Name && info.MapTallImage is not null)
                return true;
            info.Map = map.Name;
            info.MapImage = ValApi.MapArtwork(map.UUID);
            info.MapTallImage = info.MapImage;
            return true;
        }
        catch (Exception e)
        {
            Constants.Log.Warning("ShowMapAsync failed: {Message}", e.Message);
            return false;
        }
    }

    public enum GameState
    {
        Unknown, // the Riot client couldn't be asked, or didn't say
        Menus, // in the menus or the queue: no match
        AgentSelect,
        InGame
    }

    // Where you are in the game, from the Riot client running on this PC: it asks Riot's
    // servers nothing, so a match can be watched for its end as often as needed.
    public static async Task<GameState> GetLocalGameStateAsync(MatchDetails match = null)
    {
        var content = await LocalPresenceAsync().ConfigureAwait(false);
        var state = StateOf(content?.EffectiveSessionLoopState);
        if (match != null && state == GameState.InGame && content.EffectiveScore is { } score)
            match.Score = score;
        return state;
    }

    internal static async Task<PresencesPrivate> LocalPresenceAsync()
    {
        try
        {
            var presences = await GetPresencesAsync().ConfigureAwait(false);
            var mine = presences?.Presences?.FirstOrDefault(
                p => p.Puuid == Constants.Ppuuid && p.Product == "valorant"
            );
            if (mine is null || string.IsNullOrEmpty(mine.Private))
                return null;
            return JsonSerializer.Deserialize<PresencesPrivate>(
                Encoding.UTF8.GetString(Convert.FromBase64String(mine.Private))
            );
        }
        catch (Exception e)
        {
            Constants.Log.Warning("LocalPresenceAsync failed: {Message}", e.Message);
            return null;
        }
    }

    public static GameState StateOf(string sessionLoopState) =>
        sessionLoopState?.ToUpperInvariant() switch
        {
            "INGAME" => GameState.InGame,
            "PREGAME" => GameState.AgentSelect,
            "MENUS" => GameState.Menus,
            _ => GameState.Unknown
        };

    private async Task<Player> GetPrePlayerInfo(
        RiotPrePlayer riotPlayer,
        sbyte index,
        Guid[] seasonData,
        PresencesResponse presencesResponse
    )
    {
        Player player = new();
        try
        {
            var cardTask = GetCardAsync(riotPlayer.PlayerIdentity.PlayerCardId, index);
            var historyTask = GetPlayerHistoryAsync(riotPlayer.Subject, seasonData);
            var presenceTask = GetPresenceInfoAsync(riotPlayer.Subject, presencesResponse);

            await Task.WhenAll(cardTask, historyTask, presenceTask).ConfigureAwait(false);

            player.IdentityData = cardTask.Result;
            player.RankData = historyTask.Result;
            player.PlayerUiData = presenceTask.Result;
            player.IgnData = await GetIgcUsernameAsync(
                    riotPlayer.Subject,
                    riotPlayer.PlayerIdentity.Incognito,
                    false
                )
                .ConfigureAwait(false);
            player.AccountLevel = LevelText(riotPlayer.PlayerIdentity.AccountLevel);
            player.Pick = await PickOfAsync(riotPlayer).ConfigureAwait(false);
            player.TeamId = "Blue";
            player.Active = Visibility.Visible;
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetPlayerInfo() (PRE) failed for player {index}: {e}", index, e);
        }

        return player;
    }

    private async Task<Player> GetLivePlayerInfo(
        RiotLivePlayer riotPlayer,
        sbyte index,
        Guid[] seasonData,
        PresencesResponse presencesResponse
    )
    {
        Player player = new();
        try
        {
            var agentTask = GetAgentInfoAsync(riotPlayer.CharacterId);
            // Your team was loaded in agent select: their ranks and names are kept from there.
            AgentSelectTeam().TryGetValue(riotPlayer.Subject, out var known);
            var playerTask = known?.RankData is { Refused: false } loadedRank
                ? Task.FromResult(loadedRank)
                : GetPlayerHistoryAsync(riotPlayer.Subject, seasonData);
            var skinTask = GetMatchSkinInfoAsync(
                index,
                riotPlayer.Subject,
                riotPlayer.PlayerIdentity.PlayerCardId
            );
            var presenceTask = GetPresenceInfoAsync(riotPlayer.Subject, presencesResponse);

            await Task.WhenAll(agentTask, playerTask, skinTask, presenceTask).ConfigureAwait(false);

            player.IdentityData = agentTask.Result;
            player.RankData = playerTask.Result;
            player.SkinData = skinTask.Result;
            player.PlayerUiData = presenceTask.Result;
            player.IgnData =
                known?.IgnData
                ?? await GetIgcUsernameAsync(
                        riotPlayer.Subject,
                        riotPlayer.PlayerIdentity.Incognito,
                        false
                    )
                    .ConfigureAwait(false);
            player.AccountLevel = LevelText(riotPlayer.PlayerIdentity.AccountLevel);
            player.TeamId = riotPlayer.TeamId;
            player.Active = Visibility.Visible;
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetPlayerInfo() (LIVE) failed for player {index}: {e}", index, e);
        }

        return player;
    }

    private async Task GetPrePlayers(
        List<Task<Player>> playerTasks,
        PreMatchResponse matchIdInfo,
        Guid[] seasonData,
        PresencesResponse presencesResponse
    )
    {
        Task sTask = Task.Run(
            async () => seasonData = await GetSeasonsAsync().ConfigureAwait(false)
        );
        Task pTask = Task.Run(
            async () => presencesResponse = await GetPresencesAsync().ConfigureAwait(false)
        );
        await Task.WhenAll(sTask, pTask).ConfigureAwait(false);
        sbyte index = 0;

        foreach (var riotPlayer in matchIdInfo.AllyTeam.Players)
        {
            playerTasks.Add(GetPrePlayerInfo(riotPlayer, index, seasonData, presencesResponse));
            index++;
        }
    }

    private async Task GetLivePlayers(
        List<Task<Player>> playerTasks,
        LiveMatchResponse matchIdInfo,
        Guid[] seasonData,
        PresencesResponse presencesResponse
    )
    {
        Task sTask = Task.Run(
            async () => seasonData = await GetSeasonsAsync().ConfigureAwait(false)
        );
        Task pTask = Task.Run(
            async () => presencesResponse = await GetPresencesAsync().ConfigureAwait(false)
        );
        await Task.WhenAll(sTask, pTask).ConfigureAwait(false);
        sbyte index = 0;

        foreach (var riotPlayer in matchIdInfo.Players)
        {
            if (riotPlayer.IsCoach)
                continue;

            playerTasks.Add(GetLivePlayerInfo(riotPlayer, index, seasonData, presencesResponse));

            index++;
        }
    }

    private async Task<dynamic> GetMatchResponse()
    {
        if (Stage == "pre")
        {
            return await GetPreMatchDetailsAsync().ConfigureAwait(false);
        }
        return await GetLiveMatchDetailsAsync().ConfigureAwait(false);
    }

    private async Task GetPlayers(
        UpdateProgress updateProgress,
        List<Task<Player>> playerTasks,
        Guid[] seasonData,
        PresencesResponse presencesResponse
    )
    {
        var matchIdInfo = await GetMatchResponse();
        updateProgress(10);

        if (matchIdInfo == null)
            return;

        string gamePod = matchIdInfo.GamePodId;
        MatchInfo.ServerPod = gamePod;
        MatchInfo.Server = GamePods.DisplayName(gamePod);
        var pingTask = GetPartyAndServerPingAsync(gamePod);

        if (Stage == "pre")
        {
            PreMatchResponse preMatch = matchIdInfo;
            MatchInfo.Side = StartingSide(
                preMatch.AllyTeam?.TeamId,
                preMatch.Mode,
                preMatch.QueueId
            );
            _mapPath = preMatch.MapId;
            InitialPickDeadline = PickDeadline(preMatch);
            await GetPrePlayers(playerTasks, matchIdInfo, seasonData, presencesResponse);
        }
        else
        {
            LiveMatchResponse liveMatch = matchIdInfo;
            _mapPath = liveMatch.MapId;
            await GetLivePlayers(playerTasks, matchIdInfo, seasonData, presencesResponse);
        }

        var ping = await pingTask.ConfigureAwait(false);
        if (ping is not null && !string.IsNullOrEmpty(MatchInfo.Server))
            MatchInfo.Server += $" ({ping}ms)";
    }

    // Loads your party (kept for MarkYourParty) and returns your ping to the match's server.
    // The Riot client measures its ping to each server and shares the results with your party,
    // so it's read from your entry in the party. If the exact server isn't listed, the lowest
    // ping to a server in the same location is used.
    private async Task<long?> GetPartyAndServerPingAsync(string gamePod)
    {
        try
        {
            if (!await CheckAndSetPartyIdAsync().ConfigureAwait(false))
                return null;
            var party = await GetPartyDetailsAsync().ConfigureAwait(false);
            _yourParty = party;
            if (string.IsNullOrEmpty(gamePod))
                return null;
            var pings = party?.Members?.FirstOrDefault(m => m.Subject == Constants.Ppuuid)?.Pings;
            return PingFor(gamePod, pings);
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetPartyAndServerPingAsync failed: {e}", e);
            return null;
        }
    }

    public static long? PingFor(string gamePod, Ping[] pings)
    {
        var measured = (pings ?? Array.Empty<Ping>()).Where(p => p?.PingPing > 0).ToList();
        var exact = measured.FirstOrDefault(
            p => string.Equals(p.GamePodId, gamePod, StringComparison.OrdinalIgnoreCase)
        );
        if (exact is not null)
            return exact.PingPing;

        var location = GamePods.DisplayName(gamePod);
        var sameLocation = measured
            .Where(p => location != "" && GamePods.DisplayName(p.GamePodId) == location)
            .Select(p => p.PingPing)
            .ToList();
        return sameLocation.Count > 0 ? sameLocation.Min() : null;
    }

    // Each tints its players' rows. Neither green nor red: those mean wins and losses.
    private static readonly string[] PartyColours =
    {
        "#A78BFA",
        "#F5A623",
        "#4CB3FF",
        "#F472B6",
        "#E8EBF4",
        "#A3E635",
        "#C08457"
    };

    // Gives each party of two or more players its own colour. Players whose details failed to
    // load are skipped rather than stopping the colouring for everyone.
    public static void AddPlayerParties(IEnumerable<Player> players)
    {
        var withUi = players.Where(p => p?.PlayerUiData is not null).ToList();
        var parties = withUi
            .Where(p => p.PlayerUiData.PartyUuid != Guid.Empty)
            .GroupBy(p => p.PlayerUiData.PartyUuid)
            .Where(g => g.Count() > 1)
            .ToList();
        var colours = new Dictionary<Guid, string>();
        for (var i = 0; i < parties.Count; i++)
            colours[parties[i].Key] = PartyColours[i % PartyColours.Length];
        var sizes = parties.ToDictionary(g => g.Key, g => g.Count());
        foreach (var player in withUi)
        {
            var party = player.PlayerUiData.PartyUuid;
            player.PlayerUiData.PartyColour = colours.TryGetValue(party, out var colour) ? colour : "Transparent";
            player.PlayerUiData.PartyLabel = sizes.TryGetValue(party, out var size) ? PartyLabel(size) : null;
        }
    }

    public static string PartyLabel(int size) =>
        size switch
        {
            < 2 => null,
            2 => "Duo",
            3 => "Trio",
            _ => $"{size}-stack"
        };

    // Your own party, from the party service: it lists every member even when their presence
    // is missing (for example a party member who isn't on your friends list).
    private PartyResponse _yourParty;

    private void MarkYourParty(List<Player> playerList)
    {
        var members = _yourParty?.Members?.Select(m => m.Subject).ToHashSet() ?? new();
        if (members.Count < 2)
            return;
        var you = playerList.FirstOrDefault(p => p.PlayerUiData?.Puuid == Constants.Ppuuid);
        var partyId =
            you?.PlayerUiData.PartyUuid is { } id && id != Guid.Empty ? id : Partyid;
        if (partyId == Guid.Empty)
            return;
        foreach (var player in playerList)
            if (player.PlayerUiData is not null && members.Contains(player.PlayerUiData.Puuid))
                player.PlayerUiData.PartyUuid = partyId;
    }

    public async Task<List<Player>> LiveMatchOutputAsync(UpdateProgress updateProgress)
    {
        var playerList = new List<Player>();
        var playerTasks = new List<Task<Player>>();
        var seasonData = new Guid[4];
        var presencesResponse = new PresencesResponse();

        await ValApi.WaitForStartupUpdateAsync().ConfigureAwait(false);
        await GetPlayers(updateProgress, playerTasks, seasonData, presencesResponse);

        playerList.AddRange(await Task.WhenAll(playerTasks).ConfigureAwait(false));
        // The map as agent select or the match gives it: your presence can lack it then.
        await ShowMapAsync(MatchInfo, _mapPath).ConfigureAwait(false);
        updateProgress(75);

        try
        {
            MarkYourParty(playerList);
            AddPlayerParties(playerList);
        }
        catch (Exception e)
        {
            Constants.Log.Error("LiveMatchOutputAsync() party colour failed: {e}", e);
        }

        try
        {
            await NameYouAndYourPartyAsync(playerList).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Constants.Log.Error("LiveMatchOutputAsync() naming your party failed: {e}", e);
        }
        NoteHidden(playerList);

        // Kept for when the match starts: see _agentSelectTeam.
        if (Stage == "pre")
        {
            _agentSelectAt = DateTime.UtcNow;
            _agentSelectTeam = playerList
                .Where(p => p.PlayerUiData is not null)
                .GroupBy(p => p.PlayerUiData.Puuid)
                .ToDictionary(g => g.Key, g => g.First());
        }
        updateProgress(100);

        return playerList;
    }

    private async Task<Player> GetPartyPlayerInfo(Member riotPlayer, sbyte index, Guid[] seasonData)
    {
        Player player = new();

        var cardTask = GetCardAsync(riotPlayer.PlayerIdentity.PlayerCardId, index);
        // Your party can change between matches (a friend joins after their own), so the lobby
        // asks again every few minutes.
        var historyTask = GetMatchHistoryAsync(riotPlayer.Subject, PartyDataAge);
        var playerTask = GetPlayerHistoryAsync(riotPlayer.Subject, seasonData, PartyDataAge);

        await Task.WhenAll(cardTask, historyTask, playerTask).ConfigureAwait(false);

        player.IdentityData = cardTask.Result;
        player.IdentityData.Title = await GetTitleAsync(riotPlayer.PlayerIdentity.PlayerTitleId).ConfigureAwait(false);
        player.MatchHistoryData = historyTask.Result;
        player.RankData = playerTask.Result;
        player.PlayerUiData = new PlayerUIData
        {
            BackgroundColour = "#0DFFFFFF",
            PartyUuid = Partyid,
            PartyColour = "Transparent",
            Puuid = riotPlayer.Subject,
            IsYou = riotPlayer.Subject == Constants.Ppuuid
        };
        player.IgnData = await GetIgcUsernameAsync(riotPlayer.Subject, false, true)
            .ConfigureAwait(false);
        player.AccountLevel = LevelText(riotPlayer.PlayerIdentity.AccountLevel);
        player.TeamId = "Blue";
        player.Active = Visibility.Visible;
        return player;
    }

    public async Task<(List<Player> Players, Membership Custom, Guid Id)> PartyOutputAsync(
        IReadOnlyList<Player> previous, PresencesPrivate local)
    {
        await ValApi.WaitForStartupUpdateAsync().ConfigureAwait(false);
        var partyInfo = await GetPartyDetailsAsync().ConfigureAwait(false);
        if (partyInfo?.Members is not { Length: > 0 } members) return default;
        var known = previous?.Where(p => p.PlayerUiData?.PartyUuid == partyInfo.Id && p.RankData?.Refused != true)
            .ToDictionary(p => p.PlayerUiData.Puuid) ?? new();
        var missing = members.Where(m => !known.ContainsKey(m.Subject)).ToArray();
        if (missing.Length > 0)
        {
            var seasons = await GetSeasonsAsync().ConfigureAwait(false);
            var joined = await Task.WhenAll(missing.Select((m, i) => GetPartyPlayerInfo(m, (sbyte)i, seasons))).ConfigureAwait(false);
            foreach (var p in joined) known[p.PlayerUiData.Puuid] = p;
        }
        local ??= await LocalPresenceAsync().ConfigureAwait(false);
        return (members.Select(m => known[m.Subject]).ToList(), CustomMembership(partyInfo, local), partyInfo.Id);
    }

    public static Membership CustomMembership(PartyResponse party, PresencesPrivate local)
    {
        if (party == null) return null;
        var seats = party.CustomGameData?.Membership;
        // Ordinary parties can have teamOne populated too.
        var custom = local != null && (local.EffectivePartyId == Guid.Empty || local.EffectivePartyId == party.Id)
            && (local.EffectiveProvisioningFlow == "CustomGame" || local.PartyOwnerProvisioningFlow == "CustomGame");
        return custom || party.Members?.Length > 5 || seats?.TeamTwo?.Length > 0 || seats?.TeamSpectate?.Length > 0
            || seats?.TeamOneCoaches?.Length > 0 || seats?.TeamTwoCoaches?.Length > 0
            ? seats ?? new Membership() : null;
    }

    private static async Task<IgnData> GetIgcUsernameAsync(
        Guid puuid,
        bool isIncognito,
        bool inParty
    )
    {
        IgnData ignData = new();
        ignData.TrackerEnabled = Visibility.Hidden;
        ignData.TrackerDisabled = Visibility.Visible;

        if (isIncognito && !inParty)
        {
            ignData.Username = "----";
            return ignData;
        }

        ignData.Username = await GetNameServiceGetUsernameAsync(puuid).ConfigureAwait(false);

        // Every named player links to their tracker.gg profile (which says so if it's private).
        var trackerUri = TrackerProfile(ignData.Username);
        if (trackerUri != null)
        {
            ignData.TrackerEnabled = Visibility.Visible;
            ignData.TrackerDisabled = Visibility.Collapsed;
            ignData.TrackerUri = trackerUri;
            ignData.Username = ignData.Username + " 🔗";
        }

        return ignData;
    }

    public static Uri TrackerProfile(string username) =>
        string.IsNullOrEmpty(username) || username.StartsWith('#') || username.EndsWith('#')
            ? null
            : new Uri("https://tracker.gg/valorant/profile/riot/" + Uri.EscapeDataString(username));

    // The game shows you your own name and your party's even when they hide theirs from other
    // players, so WAWP does too. Anyone else who hides their name stays hidden: Riot doesn't
    // allow apps to show it.
    public static bool ShowsHiddenName(Player player, Guid yourParty) =>
        player.PlayerUiData is { } ui
        && (ui.Puuid == Constants.Ppuuid || (yourParty != Guid.Empty && ui.PartyUuid == yourParty));

    private static async Task NameYouAndYourPartyAsync(List<Player> playerList)
    {
        var yourParty =
            playerList.FirstOrDefault(p => p.PlayerUiData?.Puuid == Constants.Ppuuid)?.PlayerUiData.PartyUuid
            ?? Guid.Empty;
        await Task.WhenAll(
                playerList
                    .Where(p => p.IgnData?.Username == "----" && ShowsHiddenName(p, yourParty))
                    .Select(
                        async p =>
                            p.IgnData = await GetIgcUsernameAsync(p.PlayerUiData.Puuid, false, true)
                                .ConfigureAwait(false)
                    )
            )
            .ConfigureAwait(false);
    }

    private static async Task<IdentityData> GetAgentInfoAsync(Guid agentid)
    {
        IdentityData identityData = new();

        if (agentid == Guid.Empty)
        {
            Constants.Log.Error("GetAgentInfoAsync Failed: AgentID is empty");
            identityData.Image = null;
            identityData.Name = "";
            return identityData;
        }

        identityData.Image = new Uri(
            Constants.LocalAppDataPath + $"\\ValAPI\\agentsimg\\{agentid}.png"
        );
        var agents = JsonSerializer.Deserialize<Dictionary<Guid, string>>(
            await File.ReadAllTextAsync(Constants.LocalAppDataPath + "\\ValAPI\\agents.json")
                .ConfigureAwait(false)
        );
        agents.TryGetValue(agentid, out var agentName);
        identityData.Name = agentName;
        return identityData;
    }

    // A LiveMatch instance serves one roster. Share the parsed files between its
    // players and let the whole catalog go once their individual items are selected.
    private static Lazy<Task<Dictionary<Guid, T>>> Catalog<T>(string file) => new(async () =>
    {
        await using var stream = File.OpenRead(Path.Combine(Constants.LocalAppDataPath, "ValAPI", file));
        return await JsonSerializer.DeserializeAsync<Dictionary<Guid, T>>(stream).ConfigureAwait(false) ?? new();
    });
    private readonly Lazy<Task<Dictionary<Guid, ValCard>>> _cards = Catalog<ValCard>("cards.json");
    private readonly Lazy<Task<Dictionary<Guid, ValNameImage>>> _skins = Catalog<ValNameImage>("skinchromas.json");
    private readonly Lazy<Task<Dictionary<Guid, ValNameImage>>> _sprays = Catalog<ValNameImage>("sprays.json");
    private readonly Lazy<Task<Dictionary<Guid, string>>> _titles = Catalog<string>("titles.json");

    private async Task<IdentityData> GetCardAsync(Guid cardid, sbyte index)
    {
        if (cardid != Guid.Empty)
        {
            var cards = await _cards.Value.ConfigureAwait(false);
            cards.TryGetValue(cardid, out var card);
            // Just the picture: a "Player 1" line under their name would say nothing.
            return new IdentityData { Image = card?.Image, Art = card?.FullImage };
        }

        Constants.Log.Error("GetCardAsync Failed: CardID is empty");
        return new IdentityData();
    }

    // The title a player shows under their name, e.g. "Cringe"; null for none.
    private async Task<string> GetTitleAsync(Guid titleId)
    {
        var path = Constants.LocalAppDataPath + "\\ValAPI\\titles.json";
        if (titleId == Guid.Empty || !File.Exists(path))
            return null;
        try
        {
            var titles = await _titles.Value.ConfigureAwait(false);
            return titles?.GetValueOrDefault(titleId);
        }
        catch (Exception e)
        {
            Constants.Log.Warning("GetTitleAsync failed: {Message}", e.Message);
            return null;
        }
    }

    private readonly Lazy<Task<LoadoutElement[]>> _loadouts = new(ReadLoadoutsAsync);

    private static async Task<LoadoutElement[]> ReadLoadoutsAsync()
    {
        var response = await DoCachedRequestAsync(Method.Get,
            $"https://glz-{Constants.Shard}-1.{Constants.Region}.a.pvp.net/core-game/v1/matches/{Matchid}/loadouts",
            true).ConfigureAwait(false);
        if (response.IsSuccessful)
            return JsonSerializer.Deserialize<MatchLoadoutsResponse>(response.Content)?.Loadouts ?? Array.Empty<LoadoutElement>();
        Constants.Log.Error("GetMatchSkinInfoAsync Failed: {e}", response.ErrorException);
        return null;
    }

    private async Task<SkinData> GetMatchSkinInfoAsync(
        sbyte playerno,
        Guid subject,
        Guid cardid
    )
    {
        var loadouts = await _loadouts.Value.ConfigureAwait(false);
        if (loadouts != null)
        {

            // Find the player's loadout by their ID. The list doesn't always follow the order
            // of the players list, so going by position can show someone else's skins.
            // Fall back to the position only when the response carries no player IDs.
            var hasSubjects = loadouts.Any(
                l => l.Subject != Guid.Empty || (l.Loadout != null && l.Loadout.Subject != Guid.Empty)
            );
            var entry = hasSubjects
                ? loadouts.FirstOrDefault(
                    l => l.Subject == subject || (l.Loadout != null && l.Loadout.Subject == subject)
                )
                : playerno < loadouts.Length
                    ? loadouts[playerno]
                    : null;

            if (entry?.Loadout != null)
                return await GetSkinInfoAsync(entry.Loadout, cardid).ConfigureAwait(false);

            Constants.Log.Error("GetMatchSkinInfoAsync: no loadout found for {Subject}", subject);
            return new SkinData();
        }

        return new SkinData();
    }

    private async Task<SkinData> GetPreSkinInfoAsync(sbyte playerno, Guid cardid)
    {
        var response = await DoCachedRequestAsync(
                Method.Get,
                $"https://glz-{Constants.Shard}-1.{Constants.Region}.a.pvp.net/pregame/v1/matches/{Matchid}/loadouts",
                true
            )
            .ConfigureAwait(false);
        if (response.IsSuccessful)
            try
            {
                var content = JsonSerializer.Deserialize<PreMatchLoadoutsResponse>(
                    response.Content
                );
                return await GetSkinInfoAsync(content.Loadouts[playerno], cardid);
            }
            catch
            {
                // ignored
            }

        Constants.Log.Error("GetPreSkinInfoAsync Failed: {e}", response.ErrorException);
        return new SkinData();
    }

    // Socket that holds the equipped skin chroma on every weapon in a loadout.
    private const string SkinSocketId = "3ad1b2b2-acdb-4524-852f-954a76ddae0a";

    private async Task<SkinData> GetSkinInfoAsync(LoadoutLoadout loadout, Guid cardid)
    {
        Dictionary<Guid, ValCard> cards = null;
        Dictionary<Guid, ValNameImage> sprays = null;
        Dictionary<Guid, ValNameImage> skins = null;
        try
        {
            skins = await _skins.Value.ConfigureAwait(false);
            cards = await _cards.Value.ConfigureAwait(false);
            sprays = await _sprays.Value.ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetSkinInfoAsync failed: {e}", e);
        }

        ValNameImage defNI = new();
        ValCard card = SafeDict.GetValue(cards, cardid, new ValCard());

        // Every lookup is defensive: a weapon missing from the loadout, or a skin that
        // valorant-api.com doesn't list yet, blanks that one slot instead of the whole player.
        ValNameImage Skin(string weaponId)
        {
            if (
                loadout?.Items is null
                || !loadout.Items.TryGetValue(weaponId, out var item)
                || item?.Sockets is null
                || !item.Sockets.TryGetValue(SkinSocketId, out var socket)
                || socket?.Item is null
            )
                return defNI;
            return SafeDict.GetValue(skins, socket.Item.Id, defNI);
        }

        ValNameImage Spray(int slot)
        {
            var selections = loadout?.Sprays?.SpraySelections;
            if (selections is null || slot >= selections.Length)
                return defNI;
            return SafeDict.GetValue(sprays, selections[slot].AssetId, defNI);
        }

        var spray1 = Spray(0);
        var spray2 = Spray(1);
        var spray3 = Spray(2);
        var spray4 = Spray(3);

        var classic = Skin("29a0cfab-485b-f5d5-779a-b59f85e204a8");
        var shorty = Skin("42da8ccc-40d5-affc-beec-15aa47b42eda");
        var frenzy = Skin("44d4e95c-4157-0037-81b2-17841bf2e8e3");
        var ghost = Skin("1baa85b4-4c70-1284-64bb-6481dfc3bb4e");
        var bandit = Skin("410b2e0b-4ceb-1321-1727-20858f7f3477");
        var sheriff = Skin("e336c6b8-418d-9340-d77f-7a9e4cfe0702");
        var stinger = Skin("f7e1b454-4ad4-1063-ec0a-159e56b58941");
        var spectre = Skin("462080d1-4035-2937-7c09-27aa2a5c27a7");
        var bucky = Skin("910be174-449b-c412-ab22-d0873436b21b");
        var judge = Skin("ec845bf4-4f79-ddda-a3da-0db3774b2794");
        var bulldog = Skin("ae3de142-4d85-2547-dd26-4e90bed35cf7");
        var guardian = Skin("4ade7faa-4cf1-8376-95ef-39884480959b");
        var phantom = Skin("ee8e8d15-496b-07ac-e5f6-8fae5d4c7b1a");
        var vandal = Skin("9c82e19d-4575-0200-1a81-3eacf00cf872");
        var warden = Skin("8db0a1bf-4a50-832a-4566-faaaa6d250ca");
        var marshal = Skin("c4883e50-4494-202c-3ec3-6b8a9284f00b");
        var outlaw = Skin("5f0aaf7a-4289-3998-d5ff-eb9a5cf7ef5c");
        var operatorSkin = Skin("a03b24d3-4319-996d-0f8c-94bbfba1dfc7");
        var ares = Skin("55d8a0f4-4274-ca67-fe2c-06ab45efdf58");
        var odin = Skin("63e6c2b6-4a8e-869c-3d4c-e38355226584");
        var melee = Skin("2f59173c-4bed-b6c3-2191-dea9b58be9c7");

        // How many of their weapons have a paid skin on, for the smurf hint; unknown without
        // their loadout or the skin list.
        int? paidSkins = loadout?.Items is null || skins is null
            ? null
            : new[]
            {
                ("Classic", classic), ("Shorty", shorty), ("Frenzy", frenzy), ("Ghost", ghost),
                ("Bandit", bandit), ("Sheriff", sheriff), ("Stinger", stinger), ("Spectre", spectre),
                ("Bucky", bucky), ("Judge", judge), ("Bulldog", bulldog), ("Guardian", guardian),
                ("Phantom", phantom), ("Vandal", vandal), ("Warden", warden), ("Marshal", marshal),
                ("Outlaw", outlaw), ("Operator", operatorSkin), ("Ares", ares), ("Odin", odin),
                ("Melee", melee)
            }.Count(w => PlayerHints.IsPaidSkin(w.Item1, w.Item2.Name));

        return new SkinData
        {
            CardImage = card.Image,
            LargeCardImage = card.FullImage,
            CardName = card.Name,
            Spray1Image = spray1.Image,
            Spray1Name = spray1.Name,
            Spray2Image = spray2.Image,
            Spray2Name = spray2.Name,
            Spray3Image = spray3.Image,
            Spray3Name = spray3.Name,
            Spray4Image = spray4.Image,
            Spray4Name = spray4.Name,
            ClassicImage = classic.Image,
            ClassicName = classic.Name,
            ShortyImage = shorty.Image,
            ShortyName = shorty.Name,
            FrenzyImage = frenzy.Image,
            FrenzyName = frenzy.Name,
            GhostImage = ghost.Image,
            GhostName = ghost.Name,
            BanditImage = bandit.Image,
            BanditName = bandit.Name,
            SheriffImage = sheriff.Image,
            SheriffName = sheriff.Name,
            StingerImage = stinger.Image,
            StingerName = stinger.Name,
            SpectreImage = spectre.Image,
            SpectreName = spectre.Name,
            BuckyImage = bucky.Image,
            BuckyName = bucky.Name,
            JudgeImage = judge.Image,
            JudgeName = judge.Name,
            BulldogImage = bulldog.Image,
            BulldogName = bulldog.Name,
            GuardianImage = guardian.Image,
            GuardianName = guardian.Name,
            PhantomImage = phantom.Image,
            PhantomName = phantom.Name,
            VandalImage = vandal.Image,
            VandalName = vandal.Name,
            WardenImage = warden.Image,
            WardenName = warden.Name,
            MarshalImage = marshal.Image,
            MarshalName = marshal.Name,
            OutlawImage = outlaw.Image,
            OutlawName = outlaw.Name,
            OperatorImage = operatorSkin.Image,
            OperatorName = operatorSkin.Name,
            AresImage = ares.Image,
            AresName = ares.Name,
            OdinImage = odin.Image,
            OdinName = odin.Name,
            MeleeImage = melee.Image,
            MeleeName = melee.Name,
            PaidSkins = paidSkins
        };
    }

    public static async Task<MatchHistoryData> GetMatchHistoryAsync(Guid puuid, TimeSpan? maxAge = null)
    {
        MatchHistoryData history =
            new()
            {
                PreviousGameColours = new string[3] { "#7f7f7f", "#7f7f7f", "#7f7f7f" },
                PreviousGames = new int[3]
            };

        try
        {
            if (puuid == Guid.Empty)
            {
                Constants.Log.Error("GetMatchHistoryAsync: Puuid is null");
                return history;
            }
            var response = await DoCachedRequestAsync(
                    Method.Get,
                    $"https://pd.{Constants.Region}.a.pvp.net/mmr/v1/players/{puuid}/competitiveupdates?startIndex=0&endIndex=10&queue=competitive",
                    true,
                    maxAge: maxAge ?? PlayerDataAge
                )
                .ConfigureAwait(false);
            if (!response.IsSuccessful)
            {
                Constants.Log.Error(
                    "GetMatchHistoryAsync request failed: {e}",
                    response.ErrorException
                );
                history.Refused = response.StatusCode == System.Net.HttpStatusCode.TooManyRequests;
                return history;
            }

            var options = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
            };
            var content = JsonSerializer.Deserialize<CompetitiveUpdatesResponse>(
                response.Content,
                options
            );

            if (content?.Matches is not { Length: > 0 })
            {
                return history;
            }

            // Each ranked match's RR change, shown on that match in the player's last 5.
            foreach (var update in content.Matches)
                history.RrByMatch[update.MatchId.ToString()] = update.RankedRatingEarned;

            for (int i = 0; i < 3; i++)
            {
                if (i >= content.Matches.Length)
                    break;
                var match = content.Matches[i].RankedRatingEarned;
                history.PreviousGames[i] = Math.Abs(match);
                history.PreviousGameColours[i] = match switch
                {
                    > 0 => "#2FD0A0",
                    < 0 => "#F2545B",
                    _ => "#7f7f7f"
                };
            }
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetMatchHistoryAsync failed: {e}", e);
        }

        return history;
    }

    internal static async Task<RankData> GetPlayerHistoryAsync(
        Guid puuid,
        Guid[] seasonData,
        TimeSpan? maxAge = null
    )
    {
        var rankData = new RankData();
        var ranks = new int[4];

        rankData.RankImages = new Uri[ranks.Length];
        rankData.RankNames = new string[ranks.Length];
        Array.Fill(
            rankData.RankImages,
            new Uri(Constants.LocalAppDataPath + $"\\ValAPI\\ranksimg\\0.png")
        );
        Array.Fill(rankData.RankNames, "UNRATED");

        if (puuid == Guid.Empty)
        {
            Constants.Log.Error("GetPlayerHistoryAsync Failed: PUUID is empty");
            return rankData;
        }
        var response = await DoCachedRequestAsync(
                Method.Get,
                $"https://pd.{Constants.Region}.a.pvp.net/mmr/v1/players/{puuid}",
                true,
                maxAge: maxAge ?? PlayerDataAge
            )
            .ConfigureAwait(false);

        if (!response.IsSuccessful || string.IsNullOrEmpty(response.Content))
        {
            Constants.Log.Error(
                "GetPlayerHistoryAsync Failed: {Status} {e}",
                response.StatusCode,
                response.ErrorException
            );
            // Not cached, so the next refresh tries again.
            if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                rankData.Refused = true;
                rankData.RankNames[0] = "Rank not loaded: Riot is limiting requests";
            }
            return rankData;
        }

        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
        };
        var content = JsonSerializer.Deserialize<MmrResponse>(response.Content, options);

        var acts = _acts;
        var peakSeason = Guid.Empty;
        var seasonInfoRaw = content?.QueueSkills?.Competitive?.SeasonalInfoBySeasonId?.Act;
        if (seasonInfoRaw is null)
        {
            Constants.Log.Information(
                "GetPlayerHistoryAsync: no competitive history for {Puuid}",
                puuid
            );
        }
        else
        {
            var seasonInfo = new Dictionary<string, JsonElement>(
                seasonInfoRaw,
                StringComparer.OrdinalIgnoreCase
            );
            for (int i = 0; i < ranks.Length; i++)
            {
                if (seasonData[i] == Guid.Empty)
                    continue;
                if (!seasonInfo.TryGetValue(seasonData[i].ToString(), out var actJsonElement))
                    continue;

                var act = actJsonElement.Deserialize<ActInfo>();
                ranks[i] = ActTier(act?.CompetitiveTier ?? 0, seasonData[i]);

                // The current act's ranked record, for the win rate, and RR, for the rank bar.
                if (i == 0 && act is not null)
                {
                    rankData.CompetitiveSeason = seasonData[0];
                    rankData.ActWins = act.NumberOfWinsWithPlacements;
                    rankData.ActGames = act.NumberOfGames;
                    rankData.Rr = act.RankedRating;
                }
            }

            // The peak: the highest rank they won a game at, in any act.
            foreach (var (seasonKey, actJsonElement) in seasonInfo)
            {
                var act = actJsonElement.Deserialize<ActInfo>();
                if (act is null)
                    continue;
                if (!Guid.TryParse(seasonKey, out var season) || season == Guid.Empty)
                    continue;
                var value = PeakWinTier(act, season);
                if (value > rankData.PeakTier || (value == rankData.PeakTier && value > 0 &&
                    acts.TryGetValue(season, out var candidate) &&
                    (!acts.TryGetValue(peakSeason, out var previous) || candidate.Start > previous.Start)))
                {
                    rankData.PeakTier = value;
                    peakSeason = season;
                }
            }
        }

        // If the current act couldn't be worked out at all (Riot's content service and
        // valorant-api.com both failed), still show the rank from the player's latest
        // competitive game rather than leaving everyone as unrated.
        if (
            seasonData[0] == Guid.Empty
            && content?.LatestCompetitiveUpdate is { TierAfterUpdate: > 2 } latest
        )
            ranks[0] = ActTier(latest.TierAfterUpdate, Guid.Empty);

        if (ranks[0] >= 24 && seasonData[0] != Guid.Empty)
        {
            // Leaderboards live on the shard (Constants.Region) with the region as affinity
            // (Constants.Shard). The two only differ for LATAM and BR.
            var leaderboardResponse = await DoCachedRequestAsync(
                    Method.Get,
                    $"https://pd.{Constants.Region}.a.pvp.net/mmr/v1/leaderboards/affinity/{Constants.Shard}/queue/competitive/season/{seasonData[0]}?startIndex=0&size=0",
                    true,
                    maxAge: PlayerDataAge
                )
                .ConfigureAwait(false);
            if (leaderboardResponse.Content != null && leaderboardResponse.IsSuccessful)
            {
                var leaderboardcontent = JsonSerializer.Deserialize<LeaderboardsResponse>(
                    leaderboardResponse.Content
                );
                try
                {
                    rankData.MaxRr = leaderboardcontent.TierDetails[
                        ranks[0].ToString()
                    ].RankedRatingThreshold;
                }
                catch (Exception e)
                {
                    Constants.Log.Error(
                        "GetPlayerHistoryAsync Failed; leaderboardcontent error: {e}",
                        e
                    );
                }
            }
            else
            {
                Constants.Log.Error(
                    "GetPlayerHistoryAsync Failed; leaderboardResponse error: {e}",
                    leaderboardResponse.ErrorException
                );
            }
        }

        rankData.Tiers = ranks;
        if (ranks[0] > rankData.PeakTier)
        {
            rankData.PeakTier = ranks[0];
            peakSeason = seasonData[0];
        }
        if (rankData.PeakTier > 0 && acts.TryGetValue(peakSeason, out var peak))
            rankData.PeakAct = ActLabel(peak.Name, peak.Start);
        for (int i = 0; i < ranks.Length; i++)
        {
            rankData.RankImages[i] = RankImage(ranks[i]);
            rankData.RankNames[i] = RankName(ranks[i]);
        }
        if (rankData.PeakTier > 0)
        {
            rankData.PeakImage = RankImage(rankData.PeakTier);
            rankData.PeakName = RankName(rankData.PeakTier);
        }

        RecentMatches.NoteRank(puuid, rankData, seasonData);
        return rankData;
    }

    // Historical tier keys can exist without wins. The current rank is applied separately.
    public static int PeakWinTier(ActInfo act, Guid season)
    {
        if (act?.WinsByTier == null || act.NumberOfGames <= 0) return 0;
        var best = 0;
        foreach (var (key, wins) in act.WinsByTier)
            if (wins > 0 && wins <= act.NumberOfGames && int.TryParse(key, out var tier))
                best = Math.Max(best, ActTier(tier, season));
        return best;
    }

    // A rank as Riot numbers it today. Tiers 1 and 2 are unused; before Ascendant was added,
    // Immortal and Radiant were three tiers lower.
    public static int ActTier(int tier, Guid season)
    {
        if (tier is < 3 or > 27)
            return 0;
        if (tier >= 21 && Constants.BeforeAscendantSeasons.Contains(season))
            return tier <= 24 ? tier + 3 : 0;
        return tier;
    }

    private static Dictionary<int, string> _rankNames;

    // A rank's name, e.g. "DIAMOND 2", from valorant-api.com's list; "" if unknown.
    public static string RankName(int tier)
    {
        if (_rankNames is null)
        {
            try
            {
                _rankNames = JsonSerializer.Deserialize<Dictionary<int, string>>(
                    File.ReadAllText(Constants.LocalAppDataPath + "\\ValAPI\\competitivetiers.json")
                );
            }
            catch (Exception e)
            {
                Constants.Log.Error("Rank names unavailable: {e}", e.Message);
                return "";
            }
        }
        return _rankNames.TryGetValue(tier, out var name) ? name : "";
    }

    public static Uri RankImage(int tier) =>
        new(Constants.LocalAppDataPath + $"\\ValAPI\\ranksimg\\{tier}.png");

    private sealed record ActWindow(Guid Id, DateTimeOffset Start, DateTimeOffset End, bool IsActive, string Name);

    private static volatile Dictionary<Guid, ActWindow> _acts = new();

    public static string ActLabel(string name, DateTimeOffset start)
    {
        var match = System.Text.RegularExpressions.Regex.Match(name ?? "",
            @"(?i)(?:episode|ep|season|e|s)?\s*(\d+)?[ :/_-]*act\s*([IVX]+|\d+)\b");
        if (!match.Success)
            return start == default ? null : start.ToString("MMM yy", CultureInfo.InvariantCulture);
        var number = match.Groups[2].Value.ToUpperInvariant() switch
        {
            "I" => "1", "II" => "2", "III" => "3", "IV" => "4", "V" => "5", "VI" => "6",
            var other => other
        };
        var prefix = match.Groups[1].Value;
        if (prefix.Length > 0)
            return (prefix.Length == 1 || name.StartsWith("Ep", StringComparison.OrdinalIgnoreCase) ? "E" : "S") + prefix + " A" + number;
        return start == default ? "Act " + number : $"{start:MMM yy} A{number}";
    }

    // Returns the current act followed by the three before it, newest first.
    // Entries stay Guid.Empty when they can't be found.
    internal static async Task<Guid[]> GetSeasonsAsync()
    {
        var seasonData = new Guid[4];
        try
        {
            var acts = await GetActsFromContentServiceAsync().ConfigureAwait(false);
            if (acts.Count == 0)
                acts = await GetActsFromValApiAsync().ConfigureAwait(false);
            if (acts.Count == 0)
            {
                Constants.Log.Error("GetSeasonsAsync Failed: no act list available");
                return seasonData;
            }

            // Sort by start time instead of trusting the order of the response.
            var now = DateTimeOffset.UtcNow;
            var ordered = acts.OrderByDescending(act => act.Start).ToList();
            _acts = ordered.DistinctBy(a => a.Id).ToDictionary(a => a.Id);
            var current = ordered.FindIndex(act => act.IsActive);
            if (current < 0)
                current = ordered.FindIndex(act => act.Start <= now);
            if (current < 0)
            {
                Constants.Log.Error("GetSeasonsAsync Failed: no current act");
                return seasonData;
            }

            for (var i = 0; i < seasonData.Length && current + i < ordered.Count; i++)
                seasonData[i] = ordered[current + i].Id;
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetSeasonsAsync Failed: {Exception}", e);
        }

        return seasonData;
    }

    private static async Task<List<ActWindow>> GetActsFromContentServiceAsync()
    {
        // Any failure here returns an empty list so GetSeasonsAsync falls back to valorant-api.com.
        RestResponse response;
        ContentResponse data;
        try
        {
            response = await DoCachedRequestAsync(
                    Method.Get,
                    $"https://shared.{Constants.Region}.a.pvp.net/content-service/v3/content",
                    true,
                    maxAge: TimeSpan.FromHours(1)
                )
                .ConfigureAwait(false);

            if (!response.IsSuccessful || string.IsNullOrEmpty(response.Content))
            {
                Constants.Log.Warning(
                    "content-service returned {Status}; falling back to valorant-api.com seasons",
                    response.StatusCode
                );
                return new List<ActWindow>();
            }

            data = JsonSerializer.Deserialize<ContentResponse>(response.Content);
        }
        catch (Exception e)
        {
            Constants.Log.Warning(
                "content-service request failed; falling back to valorant-api.com seasons: {e}",
                e
            );
            return new List<ActWindow>();
        }

        return (data?.Seasons ?? Array.Empty<Event>())
            .Where(
                season =>
                    string.Equals(season.Type, "act", StringComparison.OrdinalIgnoreCase)
                    && !season.DevelopmentOnly
            )
            .Select(
                season =>
                    new ActWindow(
                        season.Id,
                        ParseTime(season.StartTime),
                        ParseTime(season.EndTime),
                        season.IsActive,
                        season.Name
                    )
            )
            .ToList();
    }

    private static async Task<List<ActWindow>> GetActsFromValApiAsync()
    {
        var response = await DoCachedRequestAsync(
                Method.Get,
                "https://valorant-api.com/v1/seasons",
                false,
                maxAge: TimeSpan.FromHours(1)
            )
            .ConfigureAwait(false);

        if (!response.IsSuccessful || string.IsNullOrEmpty(response.Content))
            return new List<ActWindow>();

        var data = JsonSerializer.Deserialize<ValApiSeasonsResponse>(response.Content);
        var now = DateTimeOffset.UtcNow;
        return (data?.Data ?? Array.Empty<ValApiSeason>())
            .Where(season => season.Type?.EndsWith("::Act", StringComparison.Ordinal) == true)
            .Select(
                season =>
                    new ActWindow(
                        season.Uuid,
                        season.StartTime,
                        season.EndTime,
                        season.StartTime <= now && now < season.EndTime,
                        season.DisplayName
                    )
            )
            .ToList();
    }

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var time
        )
            ? time
            : DateTimeOffset.MinValue;

    private static async Task<PresencesResponse> GetPresencesAsync()
    {
        var options = new RestClientOptions($"https://127.0.0.1:{Constants.Port}/chat/v4/presences")
        {
            RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
                true
        };
        using var client = new RestClient(
            options,
            configureSerialization: serializer =>
                serializer.UseSystemTextJson(
                    new JsonSerializerOptions
                    {
                        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
                    }
                )
        );
        var base64String = "";
        try
        {
            base64String = Convert.ToBase64String(
                Encoding.UTF8.GetBytes($"riot:{Constants.LPassword}")
            );
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetPresencesAsync Failed; To Base 64 failed: {Exception}", e);
            return null;
        }

        var request = new RestRequest()
            .AddHeader("Authorization", $"Basic {base64String}")
            .AddHeader("X-Riot-ClientPlatform", Constants.Platform)
            .AddHeader("X-Riot-ClientVersion", Constants.Version);
        var response = await client
            .ExecuteGetAsync<PresencesResponse>(request)
            .ConfigureAwait(false);
        if (response.IsSuccessful)
            return response.Data;
        Constants.Log.Error(
            "GetPresencesAsync Failed: {e}. Presences: {presences}",
            response.ErrorException,
            response.Data
        );
        return null;
    }

    private async Task<PlayerUIData> GetPresenceInfoAsync(Guid puuid, PresencesResponse presences)
    {
        PlayerUIData playerUiData = new() { BackgroundColour = "#0DFFFFFF", Puuid = puuid };

        try
        {
            // A player can have several presences (Riot Client, League, VALORANT). Only the
            // VALORANT one holds their party; the others don't decode as one.
            var friend = presences?.Presences?.FirstOrDefault(
                p => p.Puuid == puuid && p.Product == "valorant"
            );
            if (friend is null || string.IsNullOrEmpty(friend.Private))
                return playerUiData;
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(friend.Private));
            var content = JsonSerializer.Deserialize<PresencesPrivate>(json);
            if (content == null)
                return playerUiData;

            playerUiData.PartyUuid = content.EffectivePartyId;

            if (puuid != Constants.Ppuuid)
                return playerUiData;

            if (!InAgentSelect && StateOf(content.EffectiveSessionLoopState) == GameState.InGame)
                MatchInfo.Score = content.EffectiveScore;

            // In agent select your presence often has no map yet; agent select's own data has
            // it, and is shown once everyone has loaded (LiveMatchOutputAsync).
            var matchMap = content.EffectiveMatchMap;
            if (!await ShowMapAsync(MatchInfo, matchMap).ConfigureAwait(false) && !string.IsNullOrEmpty(matchMap))
                Constants.Log.Warning("GetPresenceInfoAsync: unknown map {Map}", matchMap);

            playerUiData.BackgroundColour = "#1C9DB2FF";
            playerUiData.IsYou = true;
            Constants.PPartyId = content.EffectivePartyId;

            if (content.EffectiveProvisioningFlow == "CustomGame")
            {
                MatchInfo.GameMode = "Custom";
                MatchInfo.GameModeImage = new Uri(
                    Constants.LocalAppDataPath
                        + "\\ValAPI\\gamemodeimg\\96bd3920-4f36-d026-2b28-c683eb0bcac5.png"
                );
                return playerUiData;
            }
            var textInfo = new CultureInfo("en-US", false).TextInfo;

            var gameModeName = "";
            var gameModeId = Guid.Parse("96bd3920-4f36-d026-2b28-c683eb0bcac5");
            QueueId = content.EffectiveQueueId;
            Status = content.EffectiveSessionLoopState;

            switch (QueueId)
            {
                case "competitive":
                    gameModeName = "Competitive";
                    break;
                case "unrated":
                    gameModeName = "Unrated";
                    break;
                case "deathmatch":
                    gameModeId = Guid.Parse("a8790ec5-4237-f2f0-e93b-08a8e89865b2");
                    break;
                case "spikerush":
                    gameModeId = Guid.Parse("e921d1e6-416b-c31f-1291-74930c330b7b");
                    break;
                case "ggteam":
                    gameModeId = Guid.Parse("a4ed6518-4741-6dcb-35bd-f884aecdc859");
                    break;
                case "newmap":
                    gameModeName = "New Map";
                    break;
                case "onefa":
                    gameModeId = Guid.Parse("4744698a-4513-dc96-9c22-a9aa437e4a58");
                    break;
                case "snowball":
                    gameModeId = Guid.Parse("57038d6d-49b1-3a74-c5ef-3395d9f23a97");
                    break;
                case "hurm":
                    gameModeId = Guid.Parse("e086db66-47fd-e791-ca81-06a645ac7661");
                    break;
                case "swiftplay":
                    gameModeId = Guid.Parse("5d0f264b-4ebe-cc63-c147-809e1374484b");
                    break;
                default:
                    gameModeName = string.IsNullOrEmpty(QueueId)
                        ? ""
                        : textInfo.ToTitleCase(QueueId);
                    break;
            }

            MatchInfo.GameMode = gameModeName;

            if (string.IsNullOrEmpty(gameModeName))
            {
                var gamemodes = JsonSerializer.Deserialize<Dictionary<Guid, string>>(
                    await File.ReadAllTextAsync(
                            Constants.LocalAppDataPath + "\\ValAPI\\gamemode.json"
                        )
                        .ConfigureAwait(false)
                );
                gamemodes.TryGetValue(gameModeId, out var gamemode);
                MatchInfo.GameMode = gamemode;
            }

            MatchInfo.GameModeImage = new Uri(
                Constants.LocalAppDataPath + $"\\ValAPI\\gamemodeimg\\{gameModeId}.png"
            );
        }
        catch (InvalidOperationException)
        {
            return playerUiData;
        }
        catch (Exception e)
        {
            Constants.Log.Error("GetPresenceInfoAsync Failed; To Base 64 failed: {Exception}", e);
        }

        return playerUiData;
    }
}
