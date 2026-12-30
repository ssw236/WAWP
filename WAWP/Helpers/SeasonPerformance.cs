using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WAWP.Objects;

namespace WAWP.Helpers;

public static partial class RecentMatches
{
    private readonly record struct Elimination(Guid Killer, Guid Victim, int Time);

    public static Dictionary<Guid, RoundTotals> RoundPerformance(JsonElement root)
    {
        var teams = new Dictionary<Guid, string>();
        var combat = new Dictionary<Guid, (int Score, int Rounds)>();
        foreach (var player in Items(root, "players"))
        {
            var id = GuidOf(player, "subject");
            if (id == Guid.Empty || Str(player, "teamId") is not { } team ||
                !player.TryGetProperty("stats", out var stats) || Int(stats, "roundsPlayed") <= 0 ||
                !stats.TryGetProperty("score", out var score) || score.ValueKind != JsonValueKind.Number) continue;
            teams[id] = team;
            combat[id] = (Int(stats, "score"), Int(stats, "roundsPlayed"));
        }
        var totals = new Dictionary<Guid, RoundTotals>();
        foreach (var round in Items(root, "roundResults"))
        {
            var winner = Str(round, "winningTeam");
            if (string.IsNullOrEmpty(winner)) continue;
            var kills = new List<Elimination>();
            var participants = new HashSet<Guid>();
            var credit = new HashSet<Guid>();
            var damage = new Dictionary<Guid, int>();
            foreach (var line in Items(round, "playerStats"))
            {
                var id = GuidOf(line, "subject");
                if (!teams.TryGetValue(id, out var team)) continue;
                participants.Add(id);
                foreach (var hit in Items(line, "damage"))
                {
                    var target = GuidOf(hit, "receiver");
                    if (!teams.TryGetValue(target, out var other) || team == other) continue;
                    var amount = Int(hit, "damage");
                    damage[id] = damage.GetValueOrDefault(id) + amount;
                    damage[target] = damage.GetValueOrDefault(target) - amount;
                }
                foreach (var kill in Items(line, "kills"))
                {
                    var killer = GuidOf(kill, "killer");
                    var victim = GuidOf(kill, "victim");
                    kills.Add(new(killer, victim, kill.TryGetProperty("roundTime", out _) ? Int(kill, "roundTime") : -1));
                    if (!teams.TryGetValue(killer, out var side) || !teams.TryGetValue(victim, out var enemy) || side == enemy)
                        continue;
                    credit.Add(killer);
                    foreach (var assist in Items(kill, "assistants"))
                        if (assist.ValueKind == JsonValueKind.String && assist.TryGetGuid(out var helper))
                            credit.Add(helper);
                }
            }
            foreach (var id in participants)
            {
                var kast = credit.Contains(id) || !kills.Any(k => k.Victim == id)
                    || kills.Any(death => death.Victim == id && death.Time >= 0 &&
                        teams.TryGetValue(death.Killer, out var opponent) && opponent != teams[id] &&
                        kills.Any(trade => trade.Victim == death.Killer && trade.Killer != id &&
                            trade.Time - death.Time is >= 0 and <= 5000 && teams.GetValueOrDefault(trade.Killer) == teams[id]));
                totals[id] = totals.GetValueOrDefault(id) +
                    new RoundTotals(1, teams[id] == winner ? 1 : 0, kast ? 1 : 0, 0, damage.GetValueOrDefault(id));
            }
        }
        foreach (var id in totals.Keys.ToArray())
        {
            // Avoid inflating ACS when the full match score is present but round data is truncated.
            if (totals[id].Rounds != combat[id].Rounds) totals.Remove(id);
            else totals[id] = totals[id] with { Combat = combat[id].Score };
        }
        return totals;
    }

    // One background request across all rosters at a time. Give live ranks/history priority.
    private static readonly SemaphoreSlim SeasonRequests = new(1);
    private static async Task<T> BackgroundRequest<T>(Func<Task<T>> request, Func<bool> active) where T : class
    {
        await SeasonRequests.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!active() || RateLimit.Active) return null;
            await Task.Delay(750).ConfigureAwait(false);
            return active() && !RateLimit.Active ? await request().ConfigureAwait(false) : null;
        }
        finally { SeasonRequests.Release(); }
    }

    public static async Task LoadSeasonAsync(Guid id, Guid season, int expected, Func<bool> active, Action<WawpScore> publish)
    {
        if (season == Guid.Empty || expected <= 0 || id == Guid.Empty) return;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var total = new RoundTotals();
        var games = 0;
        void Include(MatchSummary game)
        {
            if (games >= expected || game?.Season != season || game.Performance == null ||
                !game.Performance.TryGetValue(id, out var line) || !seen.Add(game.MatchId)) return;
            total += line;
            games++;
            publish(new WawpScore(total, games, expected));
        }

        foreach (var item in CachedHistory(id) ?? new List<HistoryEntry>())
            if (item.QueueId == "competitive") Include(CachedSummary(item.MatchId));

        for (var offset = 0; offset < expected && games < expected && active(); offset += HistoryPage)
        {
            var page = await BackgroundRequest(() => FetchHistoryAsync(id,
                $"startIndex={offset}&endIndex={offset + HistoryPage}&queue=competitive"), active).ConfigureAwait(false);
            if (page == null || page.Count == 0) return;
            foreach (var item in page)
            {
                if (!active() || games >= expected) return;
                if (item.QueueId != "competitive" || seen.Contains(item.MatchId)) continue;
                var game = CachedSummary(item.MatchId) ??
                    await BackgroundRequest(() => GetSummaryAsync(item.MatchId), active).ConfigureAwait(false);
                if (game == null && RateLimit.Active) return;
                if (game == null) continue;
                if (game.Season != Guid.Empty && game.Season != season) return;
                Include(game);
            }
            if (page.Count < HistoryPage) return;
        }
    }
}
