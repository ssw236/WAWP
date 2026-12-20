using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace WAWP.Helpers;

// Only the local player's display data. Never persist a Riot response or other players.
public sealed record SavedGame(DateTimeOffset Played, string Mode, Guid MapId, string Map,
    Guid AgentId, string Agent, string Result, string Score, string Kda, string Acs, string Headshots, string Rr)
{
    [JsonIgnore] public string RrLabel => Rr == null ? "" : Rr + " RR";
    [JsonIgnore] public string Date => Played.ToLocalTime().ToString("MMM d · h:mm tt");
    [JsonIgnore] public string Colour => Result switch { "Win" => "#2FD0A0", "Loss" => "#FF727B", _ => "#B6BDCF" };
    [JsonIgnore] public ImageSource Portrait => RecentMatches.AgentIcon(AgentId);
    [JsonIgnore] public Uri Artwork => OfflineHistory.Artwork(MapId);
}

public sealed record OfflineHistory(string Owner, DateTimeOffset Saved, List<SavedGame> Games)
{
    private static string FileName => Path.Combine(Constants.LocalAppDataPath, "recent-games.json");
    private static readonly object Gate = new();
    private static string Key(Guid id) => Convert.ToHexString(SHA256.HashData(id.ToByteArray()));

    [JsonIgnore] public string Summary =>
        $"{Games.Count(g => g.Result == "Win")}W  {Games.Count(g => g.Result == "Loss")}L    ·    Saved {Saved.ToLocalTime():MMM d, h:mm tt}";

    public static Uri Artwork(Guid id)
    {
        var path = Path.Combine(Constants.LocalAppDataPath, "ValAPI", "mapsimg", $"{id}.png");
        return File.Exists(path) ? new Uri(path) : null;
    }

    public static OfflineHistory Read()
    {
        try
        {
            if (!File.Exists(FileName)) return null;
            var data = JsonSerializer.Deserialize<OfflineHistory>(File.ReadAllText(FileName));
            return data?.Games is { Count: > 0 and <= 5 } && data.Games.All(g => g != null)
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
            if (old != null && (old.Saved > fetched || old.Games.SequenceEqual(games))) return;
            var data = new OfflineHistory(Key(player), fetched, games);
            File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(data));
            File.Move(FileName + ".tmp", FileName, true);
        }
    }
}
