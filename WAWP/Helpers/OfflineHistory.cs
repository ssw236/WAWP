using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using WAWP.Objects;

namespace WAWP.Helpers;

// Save scoreboard fields and visible Riot IDs, never authentication data or raw responses.
public sealed record SavedGame(DateTimeOffset Played, string Mode, Guid MapId, string Map,
    Guid AgentId, string Agent, string Result, string Score, string Kda, string Acs, string Headshots, string Rr)
{
    public List<SavedPlayer> Players { get; init; } = new();
    [JsonIgnore] public string TeamLabel { get; init; } = "YOUR TEAM";
    [JsonIgnore] public bool ShowScore => WawpScore.SupportsMatch(Mode);
    [JsonIgnore] public WawpScore MyScore => ShowScore ? Players.FirstOrDefault(p => p.You)?.MatchScore : null;
    public string RoundResults { get; init; } = "";
    [JsonIgnore] public IEnumerable<SavedPlayer> FirstTeam => Players.Where(p => p.Team != "Opponents");
    [JsonIgnore] public IEnumerable<SavedPlayer> SecondTeam => Players.Where(p => p.Team == "Opponents");
    [JsonIgnore] public bool HasTeams => SecondTeam.Any() && FirstTeam.Any();
    [JsonIgnore] public string OurScore => Score?.Split('-').ElementAtOrDefault(0);
    [JsonIgnore] public string TheirScore => Score?.Split('-').ElementAtOrDefault(1);
    [JsonIgnore] public IEnumerable<RoundMark> Timeline =>
        (RoundResults ?? "").Select((result, i) => new RoundMark(i + 1, result));

    public bool SameGame(SavedGame other) =>
        (this with { Players = other.Players }) == other && Players.SequenceEqual(other.Players);

    [JsonIgnore] public string RrLabel => Rr == null ? "" : Rr + " RR";
    [JsonIgnore] public string Date => Played.ToLocalTime().ToString("MMM d · h:mm tt");
    [JsonIgnore] public string Colour => Result switch { "Win" => "#21E6E6", "Loss" => "#FF5470", _ => "#B6BDCF" };
    [JsonIgnore] public ImageSource Portrait => RecentMatches.AgentIcon(AgentId);
    [JsonIgnore] public Uri Artwork => ValApi.MapArtwork(MapId);
}

public sealed record RoundMark(int Number, char Result)
{
    public string Colour => Result switch { 'W' => "#21E6E6", 'L' => "#FF5470", _ => "#A4AEC6" };
    public string Hint => $"Round {Number} · " + (Result switch { 'W' => "Won", 'L' => "Lost", _ => "No result" });
}

public sealed record SavedPlayer(Guid AgentId, string Agent, bool You, string Team, int Tier,
    int Kills, int Deaths, int Assists, int Score, int Rounds, int Damage, int Head, int Hits)
{
    public string RiotId { get; init; }
    public RoundTotals? Performance { get; init; }
    [JsonIgnore] public WawpScore MatchScore => Performance is { Rounds: > 0 } totals
        ? new WawpScore(totals, 1, 1) { SingleMatch = true } : null;
    // "YOU", or "SELECTED" for another player whose match this was opened from.
    [JsonIgnore] public string Badge { get; init; } = "YOU";
    [JsonIgnore] public string BadgeColour => Badge == "YOU" ? "#21E6E6" : "#9F7BFF";
    [JsonIgnore] public string BadgeTooltip => Badge == "YOU" ? "You" : "The player whose match you opened";
    public string MatchPlayerKey { get; init; }
    public static string KeyFor(string matchId, Guid player) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{matchId}/{player}")));
    [JsonIgnore] public Uri Tracker => RiotId?.Contains('#') == true ? LiveMatch.TrackerProfile(RiotId) : null;
    [JsonIgnore] public string DisplayName => Tracker != null ? RiotId : Agent;
    [JsonIgnore] public ImageSource Portrait => RecentMatches.AgentIcon(AgentId);
    // Their highest rank, 0 if they never had one; null until it has been looked up.
    public int? PeakTier { get; init; }
    public string PeakAct { get; init; }
    [JsonIgnore] public Uri RankIcon => Tier > 2 ? LiveMatch.RankImage(Tier) : null;
    [JsonIgnore] public string Rank => Tier > 2 ? LiveMatch.RankName(Tier) : PeakTier != null ? "Unranked" : "—";
    [JsonIgnore] public Uri PeakIcon => PeakTier > 2 ? LiveMatch.RankImage(PeakTier.Value) : null;
    [JsonIgnore] public string Peak => PeakTier > 2 ? LiveMatch.RankName(PeakTier.Value) : "—";
    [JsonIgnore] public string Kd => (Kills / (double)Math.Max(1, Deaths)).ToString("0.00");
    [JsonIgnore] public string Acs => Rounds > 0 ? (Score / Rounds).ToString() : "—";
    [JsonIgnore] public string Adr => Rounds > 0 ? (Damage / Rounds).ToString() : "—";
    [JsonIgnore] public string Hs => Hits > 0 ? $"{100 * Head / Hits}%" : "—";
}

public sealed record OfflineHistory(string Owner, DateTimeOffset Saved, List<SavedGame> Games)
{
    private static string FileName => Path.Combine(Constants.LocalAppDataPath, "recent-games.json");
    private static readonly object Gate = new();
    private static string Key(Guid id) => Convert.ToHexString(SHA256.HashData(id.ToByteArray()));

    [JsonIgnore] public string Summary =>
        $"{Games.Count(g => g.Result == "Win")}W  {Games.Count(g => g.Result == "Loss")}L    ·    Saved {Saved.ToLocalTime():MMM d, h:mm tt}";

    public static OfflineHistory Read()
    {
        try
        {
            if (!File.Exists(FileName)) return null;
            var data = JsonSerializer.Deserialize<OfflineHistory>(File.ReadAllText(FileName));
            return data?.Games is { Count: > 0 and <= 5 } && data.Games.All(g => g?.Players != null && g.Players.All(p => p != null))
                && (Constants.Ppuuid == Guid.Empty || data.Owner == Key(Constants.Ppuuid)) ? data : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Constants.Log.Warning("Could not read saved games: {Message}", ex.Message);
            return null;
        }
    }

    public static void Save(Guid player, List<SavedGame> games, DateTimeOffset fetched)
    {
        lock (Gate)
        {
            if (player == Guid.Empty || player != Constants.Ppuuid || games.Count == 0) return;
            var old = Read();
            if (old != null && (old.Saved > fetched || old.Games.Count == games.Count && old.Games.Zip(games).All(pair =>
                pair.First.SameGame(pair.Second)))) return;
            var data = new OfflineHistory(Key(player), fetched, games);
            File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(data));
            File.Move(FileName + ".tmp", FileName, true);
        }
    }
}
