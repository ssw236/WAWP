using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using WAWP.Objects;

namespace WAWP.Helpers;

// Keep only per-match round totals for the signed-in player. The file contains no Riot IDs.
public sealed class SeasonLedger
{
    // Totals counted under an older rule (KAST had a 5-second trade window) are synced again.
    private const int CurrentRule = 2;
    public int Rule { get; init; }
    public string Owner { get; init; }
    public Dictionary<string, RoundTotals> Games { get; init; } = new();

    private static string FileFor(string owner) =>
        Path.Combine(Constants.LocalAppDataPath, $"score-{owner}.json");

    public static SeasonLedger Read(Guid id, Guid season)
    {
        var key = SavedPlayer.KeyFor(season.ToString(), id);
        try
        {
            var path = FileFor(key);
            if (File.Exists(path) && JsonSerializer.Deserialize<SeasonLedger>(File.ReadAllText(path)) is { Games: not null } read
                && read.Owner == key && read.Rule == CurrentRule && read.Games.Values.All(t => t.Rounds > 0 && t.Wins >= 0 && t.Wins <= t.Rounds
                    && t.Kast >= 0 && t.Kast <= t.Rounds && t.Combat >= 0))
                return read;
        }
        catch (Exception e) { Constants.Log.Warning("Score cache unavailable: {Message}", e.Message); }
        return new SeasonLedger { Owner = key, Rule = CurrentRule };
    }

    public void Save()
    {
        try
        {
            var path = FileFor(Owner);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception e) { Constants.Log.Warning("Cannot save score cache: {Message}", e.Message); }
    }

    public WawpScore Score(int expected)
    {
        // More games than Riot counts (its count lags, or leaves one out) still make a rating.
        if (Games.Count == 0) return null;
        return new WawpScore(Games.Values.Aggregate((a, b) => a + b), Games.Count, expected)
            { Syncing = Owner != null && Games.Count < expected };
    }
}
