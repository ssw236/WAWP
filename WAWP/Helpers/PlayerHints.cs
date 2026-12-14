using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using WAWP.Objects;

namespace WAWP.Helpers;

// Hints worked out from what the cards already show, with no requests of their own: a possible
// smurf, a team's average rank, and which badges to explain. Kept apart from the views so the
// checks can test them.
public static class PlayerHints
{
    // Accounts up to this level count as new.
    public const int NewAccountLevel = 60;

    private const int PlatinumOne = 15;
    private const int IronOne = 3;

    // A fresh account that plays well but has bought little: under level 100, a K/D of 1.2 or more
    // in their last 5, and paid skins on 5 or fewer of their weapons.
    public const int LowLevel = 100;
    public const double GoodKd = 1.2;
    public const int FewPaidSkins = 5;

    // Whether a weapon's skin was bought: the defaults are named after the weapon ("Vandal"),
    // "Standard", or "Standard Melee". An unknown skin counts as a default.
    public static bool IsPaidSkin(string weapon, string skinName) =>
        !string.IsNullOrWhiteSpace(skinName)
        && !skinName.StartsWith("Standard", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(skinName, weapon, StringComparison.OrdinalIgnoreCase);

    // A possible smurf, either way:
    // - under level 100 with a K/D of 1.2+ in their last 5 and 5 or fewer paid skins on; or
    // - a new account (level 60 or under) with at least two strong signs: a high rank or peak,
    //   a high K/D or headshot rate in their last 5, or winning most of their ranked games
    //   this act.
    // Returns the reasons, or null.
    public static string SmurfHint(
        int level,
        int currentTier,
        int peakTier,
        double? kd,
        int? headshotPercent,
        int actWins,
        int actGames,
        int? paidSkins = null
    )
    {
        if (level <= 0)
            return null;

        if (level < LowLevel && kd >= GoodKd && paidSkins <= FewPaidSkins)
        {
            var skins = paidSkins == 1 ? "1 paid skin" : $"{paidSkins} paid skins";
            return $"Possible smurf: level {level}, K/D {kd.Value.ToString("0.00", CultureInfo.InvariantCulture)} in their last 5, {skins}";
        }

        if (level > NewAccountLevel)
            return null;

        var signs = new List<string>();
        var best = Math.Max(currentTier, peakTier);
        if (best >= PlatinumOne)
        {
            var name = TitleCase(LiveMatch.RankName(best));
            if (name == "")
                name = "a high rank";
            signs.Add(best > currentTier ? $"peak {name}" : name);
        }
        if (kd >= 1.5)
            signs.Add($"K/D {kd.Value.ToString("0.00", CultureInfo.InvariantCulture)} in their last 5");
        if (headshotPercent >= 30)
            signs.Add($"{headshotPercent}% headshots in their last 5");
        if (actGames >= 10 && actWins * 100 >= 65 * actGames)
            signs.Add($"{(int)Math.Round(100.0 * actWins / actGames)}% of ranked games won this act");

        return signs.Count >= 2
            ? $"Possible smurf: level {level}, {string.Join(", ", signs)}"
            : null;
    }

    // The average current rank of a team, leaving out unranked players; null if none is ranked.
    public static TeamAverage AverageRank(IEnumerable<int> tiers)
    {
        var all = tiers.ToList();
        var ranked = all.Where(t => t >= IronOne).ToList();
        if (ranked.Count == 0)
            return null;
        var tier = (int)Math.Round(ranked.Average(), MidpointRounding.AwayFromZero);
        var unranked = all.Count - ranked.Count;
        var tooltip =
            $"Average current rank of {ranked.Count} ranked {(ranked.Count == 1 ? "player" : "players")}"
            + (unranked > 0 ? $" ({unranked} unranked left out)" : "");
        return new TeamAverage(tier, TitleCase(LiveMatch.RankName(tier)), LiveMatch.RankImage(tier), tooltip);
    }

    // Which badges show in this match, for the banner above the cards that explains them;
    // null when no player has one.
    public static BadgeLegend Legend(IEnumerable<Player> players)
    {
        var all = players.Where(p => p is not null).ToList();
        bool Met(PlayedBeforeSide side) => all.Any(p => p.PlayedBefore?.Side == side);
        var legend = new BadgeLegend(
            Met(PlayedBeforeSide.WithYou),
            Met(PlayedBeforeSide.AgainstYou),
            Met(PlayedBeforeSide.Unknown),
            all.Any(p => p.SmurfHint is not null)
        );
        return legend.Any ? legend : null;
    }

    // "DIAMOND 2" → "Diamond 2".
    public static string TitleCase(string rank) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase((rank ?? "").ToLowerInvariant());
}

public sealed record TeamAverage(int Tier, string Name, Uri Image, string Tooltip);

// Which of the badges on players' portraits show in this match.
public sealed record BadgeLegend(bool WithYou, bool AgainstYou, bool SideUnknown, bool Smurf)
{
    public bool Any => WithYou || AgainstYou || SideUnknown || Smurf;
}

// What agent select says about how your team starts, for the map card beside your team. Kind
// is "Attacking" or "Defending" (spike modes), "None" (team modes without sides, like Team
// Deathmatch) or "Solo" (Deathmatch, every player for themselves). Colour is the side's, Shade
// the dark tint the map fades into, Edge the card's border. Halves are null when the mode has no
// sides; Note says why instead.
public sealed record StartInfo(
    string Kind,
    string Caption,
    string Headline,
    string Icon,
    string Colour,
    string Shade,
    string Edge,
    string Note,
    Half FirstHalf,
    Half SecondHalf,
    bool EnemyTeam
)
{
    private const string Red = "#F2545B";
    private const string Blue = "#6E8BFF";
    private const string Grey = "#C9CFDD";

    public bool HasHalves => FirstHalf is not null;

    public static StartInfo For(string side, string queueId, string mode)
    {
        if (queueId == "deathmatch")
            return new StartInfo("Solo", "THIS MODE", "FREE FOR ALL", "Crosshairs", Grey, "#14161D", "#33FFFFFF",
                "Every other player is against you.", null, null, false);
        if (side is not ("Attacking" or "Defending"))
            return new StartInfo("None", "THIS MODE", "NO SIDES", "Crosshairs", Grey, "#14161D", "#33FFFFFF",
                $"There's no attacking or defending in {(string.IsNullOrEmpty(mode) ? "this mode" : mode)}.",
                null, null, true);

        var attacking = side == "Attacking";
        var (first, second) = SwapAfter(queueId) is { } rounds
            ? ($"Rounds 1–{rounds}", $"Round {rounds + 1} on")
            : ("First half", "Second half");
        return new StartInfo(
            side,
            "YOU START ON",
            attacking ? "ATTACK" : "DEFENSE",
            attacking ? "Bomb" : "ShieldHalved",
            attacking ? Red : Blue,
            attacking ? "#2A1216" : "#121A33",
            attacking ? "#99F2545B" : "#996E8BFF",
            null,
            new Half(side, first, attacking ? Red : Blue),
            new Half(attacking ? "Defending" : "Attacking", second, attacking ? Blue : Red),
            true
        );
    }

    // The last round before the teams swap sides, where it's known for the mode.
    private static int? SwapAfter(string queueId) =>
        queueId switch
        {
            "competitive" or "unrated" or "premier" or "newmap" => 12,
            "swiftplay" => 4,
            "spikerush" => 3,
            _ => null
        };
}

// One half of a match: the side your team plays and when.
public sealed record Half(string Side, string Rounds, string Colour);
