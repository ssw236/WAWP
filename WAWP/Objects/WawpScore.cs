using System;

namespace WAWP.Objects;

// Round totals are additive, so a short match doesn't count as much as a long one.
public readonly record struct RoundTotals(int Rounds, int Wins, int Kast, int Combat, int Delta)
{
    public static RoundTotals operator +(RoundTotals a, RoundTotals b) =>
        new(a.Rounds + b.Rounds, a.Wins + b.Wins, a.Kast + b.Kast, a.Combat + b.Combat, a.Delta + b.Delta);
}

public sealed record WawpScore(RoundTotals Total, int Games, int Expected)
{
    public bool SingleMatch { get; init; }
    public static bool SupportsMatch(string mode) => mode?.Trim().ToLowerInvariant()
        is not ("deathmatch" or "hurm" or "tdm" or "team deathmatch" or "teamdeathmatch");
    public double RoundWin => 100d * Total.Wins / Total.Rounds;
    public double Kast => 100d * Total.Kast / Total.Rounds;
    public double Acs => (double)Total.Combat / Total.Rounds;
    public double DamageDelta => (double)Total.Delta / Total.Rounds;

    // Tracker Score's method: how each number ranks among all players, out of 100, weighted
    // 15% round wins, 30% KAST, 30% ACS and 25% damage difference. Tracker doesn't publish its
    // tables. These were worked out from scores it shows (200 in single matches, 17 for whole
    // acts) and land within a few points of them. One match varies far more than an act, so each
    // has its own tables: (value, percentile), with a straight line between points.
    private sealed record Curves((double At, double Percentile)[] RoundWin, (double, double)[] Kast,
        (double, double)[] Acs, (double, double)[] DamageDelta);

    private static readonly Curves MatchCurves = new(
        [(20, 0), (35, 26.2), (42, 43.4), (46, 66), (54, 78.6), (58, 99.6), (80, 100)],
        [(40, 0), (50, 4.8), (56, 12.4), (62, 23.7), (67, 35.8), (72, 52.8), (77, 70.1), (82, 84.9), (88, 97.2), (95, 100)],
        [(70, 0), (110, 4.9), (140, 15.8), (170, 30.7), (195, 45.6), (220, 60.5), (245, 73.9), (275, 85.3), (310, 95.6), (370, 100)],
        [(-100, 0), (-65, 10.4), (-45, 20.1), (-30, 31), (-15, 42.1), (0, 55.1), (15, 66.3), (35, 79.8), (60, 92.6), (110, 100)]);

    private static readonly Curves ActCurves = new(
        [(35, 0), (43.5, 1), (45.8, 4), (47.2, 12), (48.3, 19.5), (49, 29), (50.5, 59), (51.6, 75), (51.9, 81), (54.9, 94), (57.1, 98), (59, 99.5), (65, 99.9), (75, 100)],
        [(55, 0), (60, 1), (64.1, 7), (65.2, 10), (68.4, 25), (69.2, 35), (69.7, 42), (70.1, 52), (72.1, 70), (73.5, 79), (74.2, 82), (74.8, 87), (75.1, 94), (77.6, 97.2), (95, 100)],
        [(110, 0), (150, 4), (185.5, 15), (193.7, 20), (214.7, 49), (239.7, 77.5), (242.7, 80), (261.9, 90), (265, 92), (269.3, 93), (280.4, 95.5), (290, 96.8), (311, 98.5), (338, 99.4), (400, 100)],
        [(-90, 0), (-57.3, 1), (-24.4, 10), (-16.2, 19), (1, 51), (6.5, 61), (9.6, 67), (16.9, 78), (20.5, 83), (26.1, 87), (37.8, 94), (47.2, 96.3), (49.6, 97), (77, 99.3), (120, 100)]);

    private static double Percentile((double At, double Percentile)[] curve, double value)
    {
        if (value <= curve[0].At) return curve[0].Percentile;
        for (var i = 1; i < curve.Length; i++)
            if (value <= curve[i].At)
            {
                var (low, high) = (curve[i - 1], curve[i]);
                return low.Percentile + (high.Percentile - low.Percentile) * (value - low.At) / (high.At - low.At);
            }
        return curve[^1].Percentile;
    }

    private Curves Scale => SingleMatch ? MatchCurves : ActCurves;
    private double RoundWinRank => Percentile(Scale.RoundWin, RoundWin);
    private double KastRank => Percentile(Scale.Kast, Kast);
    private double AcsRank => Percentile(Scale.Acs, Acs);
    private double DamageRank => Percentile(Scale.DamageDelta, DamageDelta);

    public int Value => (int)Math.Clamp(
        Math.Round(10 + 0.99 * (1.5 * RoundWinRank + 3 * KastRank + 3 * AcsRank + 2.5 * DamageRank)),
        SingleMatch ? 100 : 10, 1000);
    public string Grade => Value switch { >= 825 => "S", >= 650 => "A", >= 475 => "B", >= 300 => "C", _ => "D" };
    private const string Dim = "#505A64";
    public string Top => Grade switch { "B" => "#F0BD4D", "D" => "#BB8A97", _ => Dim };
    public string Sides => Grade switch { "S" => "#4AD9FF", "A" => "#4DE897", _ => Dim };
    public string Base => Grade switch { "S" => "#00BDF9", "B" => "#F0BD4D", "C" => "#A1BFC6", _ => Dim };
    public bool Partial => Games < Expected;
    public bool Syncing { get; init; }
    public string Display => Syncing ? "…" : Value.ToString();
    public string Tooltip => Syncing ? $"Syncing your current competitive act · {Games}/{Expected} games\nYour rating appears when all ranked matches are available."
        : $"WAWP Score   {Grade}   {Value}/1000\n"
        + (SingleMatch ? "This match" : $"Current competitive act · {Games}/{Math.Max(Games, Expected)} games")
        + (Partial ? " · Partial" : "") + $" · {Total.Rounds} rounds\n"
        + $"Round wins   {RoundWin:0.0}%   ·   {RoundWinRank * 1.5:0}/150\nKAST   {Kast:0.0}%   ·   {KastRank * 3:0}/300\n"
        + $"ACS   {Acs:0.0}   ·   {AcsRank * 3:0}/300\n"
        + $"Damage difference / round   {DamageDelta:+0.0;-0.0;0.0}   ·   {DamageRank * 2.5:0}/250\n"
        + "Points show how each number ranks among all players.";
}
