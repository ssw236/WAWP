using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WAWP.Objects;

namespace WAWP.Helpers;

// A player's ranked tier in each recent act, and their peak.
public sealed record PlayerRank(IReadOnlyDictionary<Guid, int> Acts, int Current, int PeakTier, string PeakAct, DateTime At)
{
    // Their rank in the act a match was played in; the current one if that isn't known.
    public int In(Guid act) => Acts.TryGetValue(act, out var tier) ? tier : Current;
}

// Ranks on past scoreboards. Riot's match details only carry a rank in ranked games, so in
// every other mode it's looked up, like the peak.
public static partial class RecentMatches
{
    private static readonly TimeSpan RankAge = TimeSpan.FromHours(2);
    private static readonly ConcurrentDictionary<Guid, PlayerRank> PlayerRanks = new();

    // Someone is looking at the scoreboard, or your own games are being saved in the background.
    private static readonly RequestPacer BoardRanks = new(500);
    private static readonly RequestPacer SavedRanks = new(3000);

    // Every rank WAWP loads is noted, so players from your live matches aren't asked for again.
    public static void NoteRank(Guid puuid, RankData rank, IReadOnlyList<Guid> acts)
    {
        if (puuid == Guid.Empty || rank?.Tiers is null || acts is not { Count: > 0 } || acts[0] == Guid.Empty)
            return;
        if (PlayerRanks.Count > 500)
            foreach (var (id, old) in PlayerRanks)
                if (DateTime.UtcNow - old.At > RankAge)
                    PlayerRanks.TryRemove(id, out _);
        var tiers = new Dictionary<Guid, int>();
        for (var i = 0; i < Math.Min(acts.Count, rank.Tiers.Length); i++)
            if (acts[i] != Guid.Empty)
                tiers[acts[i]] = rank.Tiers[i];
        PlayerRanks[puuid] = new PlayerRank(tiers, rank.Tiers[0], rank.PeakTier, rank.PeakAct, DateTime.UtcNow);
    }

    private static PlayerRank KnownRank(Guid puuid) =>
        PlayerRanks.TryGetValue(puuid, out var rank) && DateTime.UtcNow - rank.At < RankAge ? rank : null;

    private static SavedPlayer Earlier(SavedGame previous, string matchId, Guid puuid)
    {
        if (previous is null) return null;
        var key = SavedPlayer.KeyFor(matchId, puuid);
        return previous.Players.FirstOrDefault(p => p.MatchPlayerKey == key);
    }

    // Adds the rank and peak. Ones saved soon after the match stay; the rank a ranked game
    // gives is the one they had in it, so that always wins.
    private static SavedPlayer WithRank(SavedPlayer row, MatchSummary game, Guid puuid, SavedGame previous)
    {
        var earlier = Earlier(previous, game.MatchId, puuid);
        var ranked = game.Queue == "competitive";
        if (earlier?.PeakTier is not null)
            return row with { Tier = ranked ? row.Tier : earlier.Tier, PeakTier = earlier.PeakTier, PeakAct = earlier.PeakAct };
        if (KnownRank(puuid) is not { } known)
            return row;
        var tier = ranked ? row.Tier : known.In(game.Season);
        return row with { Tier = tier, PeakTier = Math.Max(known.PeakTier, tier), PeakAct = known.PeakTier >= tier ? known.PeakAct : null };
    }

    // Looks up the players of a match whose rank isn't known, one after another, until Riot
    // limits requests or the page is gone. Returns whether any rank is known that previous lacks.
    private static async Task<bool> LoadRanksAsync(MatchSummary game, SavedGame previous, RequestPacer pacer,
        Func<bool> active, Action loaded = null)
    {
        var lacking = game.Players.Keys.Where(id => Earlier(previous, game.MatchId, id)?.PeakTier is null).ToList();
        bool Found() => lacking.Any(id => KnownRank(id) is not null);
        try
        {
            var wanted = lacking.Where(id => KnownRank(id) is null).ToList();
            if (wanted.Count == 0) return Found();
            var acts = await LiveMatch.GetSeasonsAsync().ConfigureAwait(false);
            if (acts[0] == Guid.Empty) return Found();
            foreach (var id in wanted)
            {
                if (KnownRank(id) is null)
                {
                    var rank = await pacer.RunAsync(() => LiveMatch.GetPlayerHistoryAsync(id, acts),
                        () => active?.Invoke() == false).ConfigureAwait(false);
                    if (rank is null || rank.Refused) break;
                }
                if (KnownRank(id) is not null)
                    loaded?.Invoke();
            }
        }
        catch (Exception e)
        {
            Constants.Log.Warning("Could not load ranks for a past match: {Message}", e.Message);
        }
        return Found();
    }
}
