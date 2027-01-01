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

    // Fixed WAWP scales, not population percentiles. Each metric contributes up to 250.
    private static double Points(double value, double low, double high) =>
        Math.Clamp((value - low) / (high - low), 0, 1) * 250;

    public int Value => (int)Math.Round(Points(RoundWin, 40, 60) + Points(Kast, 55, 85)
        + Points(Acs, 110, 310) + Points(DamageDelta, -60, 60));
    public string Grade => Value switch { >= 800 => "S", >= 600 => "A", >= 400 => "B", >= 300 => "C", _ => "D" };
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
        + $"Round wins   {RoundWin:0.0}%\nKAST   {Kast:0.0}%   (5s trade window)\n"
        + $"ACS   {Acs:0.0}\nDamage difference / round   {DamageDelta:+0.0;-0.0;0.0}\n"
        + "Each metric contributes up to 250 points.";
}
