using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WAWP.Helpers;
using WAWP.Objects;
using WAWP.ViewModels;

namespace WAWP.Checks;

// Checks WAWP before each release, with no Riot connection: which side your team starts on,
// the peak rank, win rate, smurf hint and team averages, whose names and tracker links show,
// that your team is listed first, that WAWP updates itself only with the file a release lists,
// the layout of the match view, lobby and settings at several window sizes, and that ranks
// and RR are asked for once a match and wait out a Riot rate limit. Exits with 1 if any check
// fails, which stops the release. The renders go to the folder given as the first argument
// (checks-output if none), for a look by eye.
public static class Program
{
    private static int _failures;

    [STAThread]
    public static int Main(string[] args)
    {
        var output = Path.GetFullPath(args.Length > 0 ? args[0] : "checks-output");
        Directory.CreateDirectory(output);
        Constants.Log = new Serilog.LoggerConfiguration().CreateLogger();
        Constants.LocalAppDataPath = SampleFiles.Create();
        if (args.Contains("--profile-match"))
        {
            Layout.ProfileMatch();
            return 0;
        }

        Section("Starting side");
        StartingSide();
        Section("Language");
        Languages();
        Section("Ranks and hints");
        RanksAndHints();
        ScoreChecks();
        RefreshChecks();
        var focus = Guid.NewGuid();
        var card = RecentMatches.ParseCard(focus, "sample", System.Text.Json.JsonSerializer.Serialize(new
        {
            matchInfo = new { queueID = "competitive" },
            players = new[] {
                new { subject = focus, teamId = "Red", incognito = true, gameName = "Hidden", tagLine = "NA", stats = new { kills = 15 } },
                new { subject = Guid.NewGuid(), teamId = "Blue", incognito = false, gameName = "Visible", tagLine = "EU", stats = new { kills = 9 } }
            },
            teams = new[] { new { teamId = "Blue", won = false, roundsWon = 8 }, new { teamId = "Red", won = true, roundsWon = 13 } },
            roundResults = new[] { new { winningTeam = "Red" }, new { winningTeam = "Blue" } }
        }));
        card.Rr = "+14";
        var board = card.Leaderboard();
        Check("a recent card opens its own scoreboard offline", board.Score == "13-8" && board.RoundResults == "WL"
            && board.Rr == "+14" && board.FirstTeam.Single().Kills == 15 && board.SecondTeam.Single().RiotId == "Visible#EU");
        Check("selected hidden player stays anonymous", board.FirstTeam.Single() is { Badge: "SELECTED", BadgeTooltip: not "You", RiotId: null, Tracker: null });
        // Riot's match details may carry names without saying who hides theirs. After a match that's
        // as the game shows it; a player hiding theirs in the match that's on must stay unnamed.
        var other = Guid.NewGuid();
        var named = RecentMatches.ParseCard(focus, "named", System.Text.Json.JsonSerializer.Serialize(new
        {
            matchInfo = new { queueID = "competitive" },
            players = new[] {
                new { subject = focus, teamId = "Red", gameName = "Sample", tagLine = "NA", stats = new { kills = 15 } },
                new { subject = other, teamId = "Blue", gameName = "Visible", tagLine = "EU", stats = new { kills = 9 } }
            },
            teams = new[] { new { teamId = "Blue", won = false }, new { teamId = "Red", won = true } }
        }));
        Player Row(Guid id, string name) => new()
            { PlayerUiData = new PlayerUIData { Puuid = id }, IgnData = new IgnData { Username = name } };
        LiveMatch.NoteHidden(new[] { Row(focus, "----"), Row(other, "Visible#EU") });
        var during = named.Leaderboard();
        Check("a player hiding their name in this match isn't named by an old scoreboard",
            during.FirstTeam.Single() is { RiotId: null, Tracker: null } && during.SecondTeam.Single().RiotId == "Visible#EU");
        LiveMatch.ForgetAgentSelect();
        Check("their name shows once the match is over", named.Leaderboard().FirstTeam.Single().RiotId == "Sample#NA");
        PastRanks();
        InstalledEntry();
        SharedLoads();
        Check("act label", LiveMatch.ActLabel("EPISODE 8: ACT III", default) == "E8 A3"
            && LiveMatch.ActLabel("Season 26 // Act 4", default) == "S26 A4");
        Check("agent select clock", MatchViewModel.FormatPickTime(60001) == "1:01"
            && MatchViewModel.FormatPickTime(-100) == "0:00"
            && MatchViewModel.FormatPickTime(null) == "—");
        Section("Names and trackers");
        NamesAndTrackers();
        PartyLoads();
        Section("Parties");
        Parties();
        Section("Following the match");
        FollowingTheMatch();
        var account = Guid.NewGuid();
        var found = new Helpers.Checks.DetectedMatch(account, Guid.NewGuid(), true, 100);
        Check("reuse only a fresh match for the current account",
            found.IsFresh(account, 101) && !found.IsFresh(Guid.NewGuid(), 101)
            && !found.IsFresh(account, 5100) && !(found with { Id = Guid.Empty }).IsFresh(account, 101));
        Check("only agent select and live games trigger early confirmation",
            Helpers.Checks.ActiveState(LiveMatch.GameState.AgentSelect) && Helpers.Checks.ActiveState(LiveMatch.GameState.InGame)
            && !Helpers.Checks.ActiveState(LiveMatch.GameState.Menus) && !Helpers.Checks.ActiveState(LiveMatch.GameState.Unknown));
        Check("ignore partial Riot client startup data",
            !Helpers.Checks.ValidClientEntry(new[] { "client", "1" })
            && !Helpers.Checks.ValidClientEntry("client:1:0:sample:https".Split(':'))
            && !Helpers.Checks.ValidClientEntry("client:1:1234::https".Split(':'))
            && Helpers.Checks.ValidClientEntry("client:1:1234:sample:https".Split(':')));
        Section("Teams and tiles");
        TeamOrder();
        Section("Updating itself");
        SelfUpdate();
        Section("Coming from NOWT");
        FromNowtSettings();
        Section("Layout");
        try
        {
            Layout.Run(output, args.Contains("--headless"));
        }
        catch (Exception e)
        {
            Check("the views render", false, e.ToString());
        }
        Section("Riot rate limit");
        OncePerMatch();
        RateLimitPause();

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "ALL PASSED" : $"{_failures} FAILED");
        return _failures == 0 ? 0 : 1;
    }

    public static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail == "" ? "" : "  (" + detail + ")")}");
        if (!ok)
            _failures++;
    }

    private static void Section(string name)
    {
        Console.WriteLine();
        Console.WriteLine($"== {name}");
    }

    // Game mode paths as Riot sends them (named as valorant-api.com lists them).
    private static string ModePath(string folder, string name) => $"/Game/GameModes/{folder}/{name}.{name}_C";

    private static void StartingSide()
    {
        var swiftplay = ModePath("_Development/Swiftplay_EndOfRoundCredits", "SwiftPlay_GameMode");
        var standard = ModePath("Bomb", "BombGameMode");
        var cases = new (string Team, string Mode, string Queue, string Expected)[]
        {
            ("Red", standard, "competitive", "Attacking"),
            ("Blue", standard, "unrated", "Defending"),
            ("Red", standard, "premier", "Attacking"),
            ("Blue", swiftplay, "swiftplay", "Defending"),
            ("Red", swiftplay, "swiftplay", "Attacking"),
            ("Red", ModePath("SomeNewSwiftplayPath", "Mode"), "swiftplay", "Attacking"),
            ("Red", ModePath("QuickBomb", "QuickBombGameMode"), "spikerush", "Attacking"),
            ("Red", ModePath("OneForAll", "OneForAll_GameMode"), "onefa", "Attacking"),
            ("Blue", ModePath("AROS", "AROS_GameMode"), "", "Defending"),
            ("Red", "", "", "Attacking"),
            ("Red", ModePath("Deathmatch", "DeathmatchGameMode"), "deathmatch", ""),
            ("Blue", ModePath("HURM", "HURM"), "hurm", ""),
            ("Red", ModePath("GunGame", "GunGameTeamsGameMode"), "ggteam", ""),
            ("Red", ModePath("SnowballFight", "SnowballFightGameMode"), "snowball", ""),
            ("Red", ModePath("Skirmish", "SkirmishGameMode"), "", ""),
            ("Red", ModePath("Dodgeball", "Dodgeball_GameMode"), "", ""),
            (null, swiftplay, "swiftplay", ""),
        };
        foreach (var (team, mode, queue, expected) in cases)
        {
            var side = LiveMatch.StartingSide(team, mode, queue);
            var label = mode.Split('/').Last().Split('.')[0];
            Check(
                $"{team ?? "no team"} in {(queue == "" ? "a custom game" : queue)} ({(label == "" ? "no mode" : label)}) is {(expected == "" ? "no side" : expected)}",
                side == expected,
                side == expected ? "" : $"got \"{side}\""
            );
        }
    }

    // The installer's pick, else the language in use, else Windows' own, else English; and the
    // installer offers exactly the languages WAWP has.
    private static void Languages()
    {
        Check("a new install follows Windows' language", AppLanguage.Choose(null, "", "de") == "de");
        Check("the installer's pick wins", AppLanguage.Choose("fr", "de", "en") == "fr");
        Check("an existing choice stays when nothing is picked", AppLanguage.Choose(null, "ja", "de") == "ja");
        Check("a language WAWP doesn't have becomes English", AppLanguage.Choose("xx", "nb", "fi") == "en");

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "WAWP.iss"))) root = root.Parent;
        if (root == null) { Check("the installer script is found", false); return; }
        var translated = Directory.GetFiles(Path.Combine(root.FullName, "WAWP", "Properties"), "Resources.*.resx")
            .Select(f => Path.GetFileName(f).Split('.')[1]).OrderBy(c => c, StringComparer.Ordinal).ToList();
        Check("WAWP offers each language it's translated to", translated.SequenceEqual(AppLanguage.Supported.OrderBy(c => c, StringComparer.Ordinal)),
            string.Join(" ", translated));
        var script = File.ReadAllText(Path.Combine(root.FullName, "WAWP.iss"));
        var offered = System.Text.RegularExpressions.Regex.Matches(script, @"OfferLanguage\('(\w+)', '([^']+)'\)")
            .Select(m => m.Groups[1].Value).OrderBy(c => c, StringComparer.Ordinal).ToList();
        Check("the installer offers the same languages", offered.SequenceEqual(translated), string.Join(" ", offered));
        Check("the installer keeps the pick where WAWP reads it",
            script.Contains($"Subkey: \"{AppLanguage.Key}\"") && script.Contains($"ValueName: \"{AppLanguage.ValueName}\""));
    }

    private static void RefreshChecks()
    {
        var id = Guid.NewGuid();
        var local = new PresencesPrivate { PartyId = id, PartySize = 3, PartyVersion = 4 };
        Check("party join and leave trigger refresh", HomeViewModel.PartyChanged(local, id, 4, 2)
            && HomeViewModel.PartyChanged(local, id, 4, 4));
        Check("unchanged local party stays quiet", !HomeViewModel.PartyChanged(local, id, 4, 3));
        Check("same-size party replacement and team swaps refresh", HomeViewModel.PartyChanged(local, Guid.NewGuid(), 4, 3)
            && HomeViewModel.PartyChanged(local, id, 3, 3));
        var nested = new PresencesPrivate { PartyPresenceData = new PartyPresenceData { PartyId = id.ToString(), PartySize = 2, PartyVersion = 5 } };
        Check("nested party presence detects departures and settles", HomeViewModel.PartyChanged(nested, id, 4, 3)
            && !HomeViewModel.PartyChanged(nested, id, 5, 2));

        var act = Guid.NewGuid();
        var ledger = SeasonLedger.Read(id, act);
        for (var i = 0; i < 50; i++) ledger.Games[SavedPlayer.KeyFor(i.ToString(), id)] = new(20, 12, 17, 6000, 1100);
        var previous = ledger.Score(50).Value;
        ledger.Save();
        var restored = SeasonLedger.Read(id, act);
        Check("incomplete sync never publishes a provisional personal rating", restored.Score(51) is { Syncing: true, Display: "…" });
        restored.Games.TryAdd(SavedPlayer.KeyFor("50", id), new(20, 0, 0, 0, -1200));
        restored.Games.TryAdd(SavedPlayer.KeyFor("50", id), new(20, 0, 0, 0, -1200));
        Check("one bad game updates the entire act exactly once after restart",
            restored.Score(51) is { Games: 51, Syncing: false } score && score.Value < previous && score.Value > previous - 50);
        Check("the rating stays when WAWP has a game more than Riot counts",
            restored.Score(50) is { Syncing: false, Partial: false } over && over.Display != "…");
        WawpScore Rated(string state) => RecentMatches.ParseCard(id, state, System.Text.Json.JsonSerializer.Serialize(new
        {
            matchInfo = new { queueID = "competitive", completionState = state },
            players = new[] { new { subject = id, teamId = "Red", stats = new { kills = 1, score = 200, roundsPlayed = 1 } } },
            teams = new[] { new { teamId = "Red", won = true } },
            roundResults = new[] { new { winningTeam = "Red", playerStats = new[] { new { subject = id } } } }
        })).Leaderboard().MyScore;
        Check("a remade match isn't rated", Rated("Completed") is not null && Rated("VoteRemade") is null);
        Check("score caches isolate acts and accounts", SeasonLedger.Read(id, Guid.NewGuid()).Games.Count == 0
            && SeasonLedger.Read(Guid.NewGuid(), act).Games.Count == 0);

        var gate = new RecentMatches.RequestPacer(40);
        var starts = new List<long>();
        var calls = Enumerable.Range(0, 3).Select(_ => gate.RunAsync(() =>
        {
            starts.Add(Environment.TickCount64);
            return System.Threading.Tasks.Task.FromResult("ok");
        }, () => false)).ToArray();
        System.Threading.Tasks.Task.WaitAll(calls);
        Check("detail reads are spaced even with concurrent callers", starts.Count == 3 && starts[2] - starts[0] >= 70);
        var order = new List<string>();
        System.Threading.Tasks.Task<string> Read(string name, bool first) => gate.RunAsync(() =>
        {
            lock (order) order.Add(name);
            return System.Threading.Tasks.Task.FromResult(name);
        }, () => false, first);
        var line = Enumerable.Range(0, 6).Select(i => Read($"card {i}", false)).ToList();
        line.Add(Read("party", true));
        System.Threading.Tasks.Task.WaitAll(line.ToArray());
        Check("the party search goes ahead of waiting last 5 cards, which all still load",
            order.Count == 7 && order.IndexOf("party") <= 2, string.Join(", ", order));
        gate.BackOff();
        Check("a throttled endpoint slows subsequent reads", gate.Spacing == 80);
        Check("held calls skip network work", gate.RunAsync(() => System.Threading.Tasks.Task.FromResult("sent"),
            () => true).GetAwaiter().GetResult() == null);
    }

    private static void ScoreChecks()
    {
        var blue = Guid.NewGuid();
        var ally = Guid.NewGuid();
        var red = Guid.NewGuid();
        var assist = Guid.NewGuid();
        object Player(Guid subject, string teamId) => new { subject, teamId, stats = new { score = 210, roundsPlayed = 1 } };
        object Kill(Guid killer, Guid victim, int roundTime, params Guid[] assistants) => new { killer, victim, roundTime, assistants };
        object Stats(Guid subject, Guid receiver, int damage, params object[] kills) =>
            new { subject, damage = new[] { new { receiver, damage } }, kills };
        Dictionary<Guid, RoundTotals> Round(int trade) => RecentMatches.RoundPerformance(System.Text.Json.JsonSerializer.SerializeToElement(new
        {
            players = new[] { Player(blue, "Blue"), Player(ally, "Blue"), Player(red, "Red"), Player(assist, "Blue") },
            roundResults = new[] { new { winningTeam = "Blue", playerStats = new[] {
                Stats(blue, red, 30), Stats(ally, red, 120, Kill(ally, red, trade, assist)),
                Stats(red, blue, 150, Kill(red, blue, 1000), Kill(red, assist, 1500)), Stats(assist, ally, 50)
            } } }
        }));
        var totals = Round(4000);
        foreach (var queue in new[] { "competitive", "swiftplay", "unrated", "spikerush", "custom", "deathmatch", "hurm" })
        {
            var match = RecentMatches.ParseCard(blue, "local", System.Text.Json.JsonSerializer.Serialize(new
            {
                matchInfo = new { queueID = queue },
                players = new[] { Player(blue, "Blue"), Player(red, "Red") },
                roundResults = new[] { new { winningTeam = "Blue", playerStats = new[] {
                    Stats(blue, red, 150, Kill(blue, red, 800)), Stats(red, blue, 30) } } }
            })).Leaderboard();
            Check($"post-match score eligibility for {queue}", queue is "deathmatch" or "hurm"
                ? !match.ShowScore && match.Players.All(p => p.MatchScore == null)
                : match.ShowScore && match.MyScore is { SingleMatch: true, DamageDelta: 120 }
                    && match.MyScore.Tooltip.Contains("This match"));
        }
        Check("KAST counts a three-second trade, win, ACS and net enemy damage", totals[blue] == new RoundTotals(1, 1, 1, 210, -120));
        Check("KAST excludes late trades and includes assists", Round(4501)[blue].Kast == 0 && Round(4501)[assist].Kast == 1);
        Check("KAST counts a round once and ignores friendly damage", totals[ally].Kast == 1 && totals[ally].Delta == 120 && totals[red].Wins == 0);
        var average = new WawpScore(new(100, 50, 70, 21000, 0), 5, 8);
        Check("WAWP midpoint and incomplete coverage", average.Value is > 475 and < 525 && average.Grade == "B" && average.Partial);
        Check("score bounded from zero to one thousand", new[] { true, false }.All(one =>
                new WawpScore(new(10, 10, 10, 5000, 2000), 1, 1) { SingleMatch = one }.Value == 1000
                && new WawpScore(new(10, 0, 0, 0, -2000), 1, 1) { SingleMatch = one }.Value == (one ? 100 : 10)));
        // Tracker Scores read from tracker.gg: rounds, rounds won, KAST %, ACS, damage difference.
        var matches = new (int Rounds, int Won, double Kast, int Acs, int Delta, int Tracker)[]
        {
            (22, 9, 77, 387, 73, 815), (22, 9, 64, 178, -35, 324), (22, 9, 73, 155, -30, 384), (22, 13, 95, 302, 47, 944),
            (22, 13, 73, 140, -29, 449), (19, 13, 68, 298, 8, 700), (19, 13, 79, 127, -21, 511), (19, 6, 84, 272, -43, 607),
            (19, 6, 53, 239, 17, 443), (22, 13, 86, 269, 16, 847), (21, 13, 81, 387, 102, 943), (18, 5, 83, 230, -19, 580),
            (14, 13, 93, 428, 162, 1000), (14, 1, 43, 114, -93, 100), (26, 12, 73, 269, 35, 704), (28, 15, 64, 222, 14, 554),
            (28, 13, 82, 296, 41, 845), (23, 10, 83, 286, 40, 810)
        };
        string Off(string what, int rounds, int won, double kast, double acs, double delta, int tracker, bool one, int slack)
        {
            // Scaled up so rounding to whole rounds doesn't blur the percentages.
            var totals = new RoundTotals(rounds * 1000, won * 1000, (int)Math.Round(one
                ? Math.Round(kast * rounds / 100) * 1000 : kast * rounds * 10), (int)(acs * rounds * 1000), (int)(delta * rounds * 1000));
            var ours = new WawpScore(totals, 1, 1) { SingleMatch = one }.Value;
            return Math.Abs(ours - tracker) <= slack ? null : $"{what} {tracker}: {ours}";
        }
        var far = matches.Select(m => Off("match", m.Rounds, m.Won, m.Kast, m.Acs, m.Delta, m.Tracker, true, 20)).Where(x => x != null).ToList();
        Check("match scores are close to Tracker's", far.Count == 0, string.Join(", ", far));
        var acts = new (int Won, double Kast, double Acs, double Delta, int Tracker)[]
        {
            (5164, 75.11, 264.97, 19.03, 876), (5901, 77.64, 337.89, 76.96, 987), (5192, 72.12, 287.24, 47.48, 862), (4576, 68.36, 193.72, -24.42, 174),
            (4902, 69.72, 269.33, 20.46, 659), (4835, 74.73, 242.81, 16.86, 733), (5708, 73.52, 280.4, 37.36, 906), (4375, 64.06, 239.33, 7.86, 423),
            (4716, 74.31, 290.13, 38.29, 803), (5048, 70.06, 242.59, 9.64, 655), (4829, 74.15, 261.86, 26.09, 759), (5494, 74.87, 311.17, 49.55, 934)
        };
        far = acts.Select(a =>
        {
            var ours = new WawpScore(new(10000, a.Won, (int)Math.Round(a.Kast * 100), (int)(a.Acs * 10000), (int)(a.Delta * 10000)), 1, 1).Value;
            return Math.Abs(ours - a.Tracker) <= 15 ? null : $"act {a.Tracker}: {ours}";
        }).Where(x => x != null).ToList();
        Check("act scores are close to Tracker's", far.Count == 0, string.Join(", ", far));
        string GradeAt(int value) => Enumerable.Range(0, 1001).Select(i => new WawpScore(new(1000, 500, 400 + i / 2, 70000 + i * 300, -100000 + i * 210), 1, 1) { SingleMatch = true })
            .OrderBy(s => Math.Abs(s.Value - value)).First().Grade;
        Check("crowns change colour where Tracker's do", string.Concat(new[] { 290, 310, 470, 480, 640, 660, 815, 845 }.Select(GradeAt)) == "DCCBBAAS");
    }

    private static void RanksAndHints()
    {
        var beforeAscendant = Constants.BeforeAscendantSeasons[0];
        Check("unused tiers count as unranked", LiveMatch.ActTier(1, Guid.Empty) == 0);
        Check("Immortal 1 before Ascendant is Immortal 1 today", LiveMatch.ActTier(21, beforeAscendant) == 24);
        Check("Radiant before Ascendant is Radiant today", LiveMatch.ActTier(24, beforeAscendant) == 27);
        Check("ranks since Ascendant stay as they are", LiveMatch.ActTier(21, Guid.NewGuid()) == 21);
        var oct23 = Guid.Parse("4401f9fd-4170-2e4c-4bc3-f3b4d7d150d1");
        var history = new ActInfo { NumberOfGames = 12, CompetitiveTier = 27,
            WinsByTier = new() { ["23"] = 4, ["27"] = 0, ["25"] = -1, ["26"] = 17, ["99"] = 1 } };
        Check("zero-win Radiant and invalid tiers do not inflate the October 2023 peak", LiveMatch.PeakWinTier(history, oct23) == 23);
        history.WinsByTier["27"] = 1;
        Check("confirmed Radiant win counts", LiveMatch.PeakWinTier(history, oct23) == 27);
        history.NumberOfGames = 0;
        Check("unplayed acts do not contribute a peak", LiveMatch.PeakWinTier(history, oct23) == 0);
        Check("legacy Radiant win is normalized once", LiveMatch.PeakWinTier(
            new ActInfo { NumberOfGames = 2, WinsByTier = new() { ["24"] = 1 } }, beforeAscendant) == 27);

        var record = new RankData { ActWins = 33, ActGames = 61 };
        Check("win rate is wins over games", record.WinRate == "54%", record.WinRate);
        Check("win rate tooltip says the record", record.WinRateTooltip == "Ranked this act: 33 wins in 61 games", record.WinRateTooltip);
        Check("no ranked games, no win rate", new RankData().WinRate is null);

        var gold = PlayerHints.AverageRank(new[] { 12, 13, 14, 0 });
        Check("team average leaves out the unranked", gold?.Tier == 13 && gold.Name == "Gold 2", $"{gold?.Tier} {gold?.Name}");
        Check("team average says who was left out", gold?.Tooltip.Contains("1 unranked left out") == true, gold?.Tooltip);
        Check("no ranked players, no average", PlayerHints.AverageRank(new[] { 0, 0 }) is null);
        var high = PlayerHints.AverageRank(new[] { 24, 27 });
        Check("team average rounds to the nearest rank", high?.Tier == 26 && high.Name == "Immortal 3", $"{high?.Tier} {high?.Name}");

        string Hint(int level, int tier, int peak, double? kd, int? hs, int wins = 0, int games = 0) =>
            PlayerHints.SmurfHint(level, tier, peak, kd, hs, wins, games);
        var diamond = Hint(25, 19, 19, 1.8, 20);
        Check(
            "new account at Diamond with a high K/D is a possible smurf",
            diamond is not null && diamond.Contains("level 25") && diamond.Contains("Diamond 2") && diamond.Contains("K/D 1.80"),
            diamond ?? "no hint"
        );
        var peak = Hint(40, 14, 18, 1.2, 20, 14, 20);
        Check(
            "a high peak and most games won count",
            peak is not null && peak.Contains("peak Diamond 1") && peak.Contains("70% of ranked games won"),
            peak ?? "no hint"
        );
        Check("strong aim alone on a new account counts", Hint(40, 10, 10, 1.6, 32) is not null);
        Check("one sign is not enough", Hint(40, 16, 16, 1.0, 20) is null);
        Check("a new account with nothing unusual gets no hint", Hint(25, 12, 12, 1.0, 20) is null);
        Check("an established account gets no hint", Hint(200, 19, 19, 1.8, 35) is null);

        // Under level 100, K/D 1.2+ and 5 or fewer paid skins is enough on its own.
        string Skins(int level, double? kd, int? paid) => PlayerHints.SmurfHint(level, 10, 10, kd, 18, 0, 0, paid);
        var fresh = Skins(85, 1.3, 3);
        Check(
            "under 100 with a good K/D and few paid skins is a possible smurf",
            fresh == "Possible smurf: level 85, K/D 1.30 in their last 5, 3 paid skins",
            fresh ?? "no hint"
        );
        Check("5 paid skins still counts as few", Skins(85, 1.2, 5) is not null);
        Check("6 paid skins is too many for that sign", Skins(85, 1.5, 6) is null);
        Check("a K/D under 1.2 doesn't count", Skins(85, 1.19, 0) is null);
        Check("level 100 is too high for that sign", Skins(100, 1.5, 0) is null);
        Check("unknown skins don't count as few", Skins(85, 1.5, null) is null);
        Check("no hint says it's a guess", Hint(25, 19, 19, 1.8, 20)?.Contains("guess") == false);

        Check("a weapon's own name is its default skin", !PlayerHints.IsPaidSkin("Vandal", "Vandal"));
        Check("Standard skins are defaults", !PlayerHints.IsPaidSkin("Melee", "Standard Melee") && !PlayerHints.IsPaidSkin("Ghost", "Standard"));
        Check("an unknown skin is a default", !PlayerHints.IsPaidSkin("Vandal", null));
        Check("a named skin is paid", PlayerHints.IsPaidSkin("Vandal", "Prime Vandal"));
        Check("a hidden level gets no hint", Hint(0, 19, 19, 1.8, 35) is null);

        Check("no badges, no badge banner", PlayerHints.Legend(new[] { new Player(), new Player() }) is null);
        var legend = PlayerHints.Legend(
            new[]
            {
                new Player { PlayedBefore = new PlayedBeforeInfo("Played against you", PlayedBeforeSide.AgainstYou) },
                new Player { SmurfHint = "Possible smurf" },
                new Player()
            }
        );
        Check(
            "the badge banner lists only the badges in the match",
            legend == new BadgeLegend(WithYou: false, AgainstYou: true, SideUnknown: false, Smurf: true),
            legend?.ToString() ?? "no banner"
        );

        Check("ranked matches are titled RANKED", MatchViewModel.ModeLabel("competitive", "Competitive") == "RANKED");
        Check("other modes use their name", MatchViewModel.ModeLabel("swiftplay", "Swiftplay") == "SWIFTPLAY");
    }

    private static void NamesAndTrackers()
    {
        var link = LiveMatch.TrackerProfile("Player One#NA1")?.AbsoluteUri;
        Check(
            "every named player links to their tracker",
            link == "https://tracker.gg/valorant/profile/riot/Player%20One%23NA1",
            link ?? "no link"
        );
        Check(
            "a name that didn't load gets no link",
            LiveMatch.TrackerProfile(null) is null
                && LiveMatch.TrackerProfile("") is null
                && LiveMatch.TrackerProfile("#") is null
        );

        var you = Guid.NewGuid();
        var yourParty = Guid.NewGuid();
        Constants.Ppuuid = you;
        Player Sample(Guid puuid, Guid party) =>
            new() { PlayerUiData = new PlayerUIData { Puuid = puuid, PartyUuid = party } };
        Check("your own name shows even if you hide it", LiveMatch.ShowsHiddenName(Sample(you, yourParty), yourParty));
        Check(
            "your party's names show even if they hide them",
            LiveMatch.ShowsHiddenName(Sample(Guid.NewGuid(), yourParty), yourParty)
        );
        Check(
            "anyone else who hides their name stays hidden",
            !LiveMatch.ShowsHiddenName(Sample(Guid.NewGuid(), Guid.NewGuid()), yourParty)
                && !LiveMatch.ShowsHiddenName(Sample(Guid.NewGuid(), Guid.Empty), Guid.Empty)
        );
    }

    // Your team is listed first, whichever colour Riot gives it.
    private static void TeamOrder()
    {
        var you = Guid.NewGuid();
        Player On(string team, Guid? puuid = null) =>
            new() { TeamId = team, PlayerUiData = new PlayerUIData { Puuid = puuid ?? Guid.NewGuid() } };

        var red = MatchViewModel.Arrange(new[] { On("Blue"), On("Blue"), On("Red", you), On("Red") }, "competitive", you);
        Check(
            "your team is listed first when Riot calls it Red",
            red.First.Count == 2 && red.First.All(p => p.TeamId == "Red") && red.FirstTitle == "Your team" && red.SecondTitle == "Enemy team"
        );
        var blue = MatchViewModel.Arrange(new[] { On("Blue", you), On("Red"), On("Red") }, "competitive", you);
        Check("and when Riot calls it Blue", blue.First.Count == 1 && blue.First[0].TeamId == "Blue" && blue.Second.Count == 2);
        var select = MatchViewModel.Arrange(new[] { On("Red", you), On("Red") }, "competitive", you);
        Check("agent select shows your team alone", select.First.Count == 2 && select.Second.Count == 0);
        var deathmatch = MatchViewModel.Arrange(Enumerable.Range(0, 14).Select(_ => On("Blue")).ToList(), "deathmatch", you);
        Check(
            "deathmatch is one table of everyone",
            deathmatch.First.Count == 14 && deathmatch.Second.Count == 0 && deathmatch.FirstTitle == "Players"
        );
        var watching = MatchViewModel.Arrange(new[] { On("Blue"), On("Red") }, "custom", you);
        Check("a match you're only watching names neither team yours", watching.FirstTitle == "Blue team" && watching.SecondTitle == "Red team");

        var name = new IgnData { Username = "Player One#NA1 🔗" };
        Check("a name shows apart from its tag", name.NamePart == "Player One" && name.TagPart == "#NA1" && !name.Hidden);
        Check("a hidden name is marked as hidden", new IgnData { Username = "----" }.Hidden);
        var tile = new RecentMatch { ResultLetter = "W" };
        var before = tile.Label;
        tile.Rr = "+21";
        Check("a match tile says W or L until its RR is known", before == "W" && tile.Label == "+21");
    }

    // WAWP updates itself from the release's update.json: see WAWP/Helpers/Updater.cs.
    private static void SelfUpdate()
    {
        static string Hash(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        var newer = new byte[] { 1, 2, 3, 4, 5 };
        // As .github/workflows/build.yml writes it.
        var json =
            "{\r\n  \"version\": \"1.11.0\",\r\n  \"runtime\": 10,\r\n  \"exe\": { \"size\": 5, \"sha256\": \""
            + Hash(newer)
            + "\" },\r\n  \"installer\": { \"size\": 7, \"sha256\": \""
            + new string('a', 64)
            + "\" }\r\n}";
        var manifest = Updater.ParseManifest(json);
        Check(
            "a release's update.json is read",
            manifest is { Runtime: 10, InstallerOnly: false, Exe.Size: 5, Installer.Size: 7 } && manifest.Version == new Version(1, 11, 0)
        );
        Check(
            "a damaged update.json is ignored",
            Updater.ParseManifest("not json") is null
                && Updater.ParseManifest("{}") is null
                && Updater.ParseManifest(json.Replace("1.11.0", "latest")) is null
                && Updater.ParseManifest(json.Replace(Hash(newer), "https://example.com/WAWP.exe")) is { Exe: null }
        );

        var current = new Version(1, 10, 1);
        Check("a newer release replaces WAWP.exe in place", Updater.Decide(current, manifest, 10, true) == Updater.Plan.Replace);
        Check("the same or an older release changes nothing",
            Updater.Decide(new Version(1, 11, 0), manifest, 10, true) == Updater.Plan.None
                && Updater.Decide(new Version(2, 0, 0), manifest, 10, true) == Updater.Plan.None
                && Updater.Decide(current, null, 10, true) == Updater.Plan.None);
        Check("a release on a newer .NET goes through the installer", Updater.Decide(current, manifest, 9, true) == Updater.Plan.Installer);
        Check(
            "a release that says so goes through the installer",
            Updater.Decide(current, manifest with { InstallerOnly = true }, 10, true) == Updater.Plan.Installer
        );
        Check("a development build is never replaced", Updater.Decide(current, manifest, 10, false) == Updater.Plan.None);

        var folder = Path.Combine(Path.GetTempPath(), "nowt-checks-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var running = Path.Combine(folder, "WAWP.exe");
            var download = Path.Combine(folder, "WAWP-1.11.0.exe");
            File.WriteAllBytes(running, new byte[] { 9, 9, 9 });
            File.WriteAllBytes(download, newer);
            Check("a download that is the release's file is accepted", Updater.Matches(download, manifest.Exe));
            File.WriteAllBytes(download, new byte[] { 1, 2, 3, 4, 6 });
            Check("a download that differs by one byte is refused", !Updater.Matches(download, manifest.Exe));
            File.WriteAllBytes(download, new byte[] { 1, 2, 3, 4 });
            Check("a download that is cut short is refused", !Updater.Matches(download, manifest.Exe));

            File.WriteAllBytes(download, newer);
            // Held open the way Windows holds a running program: it can be renamed, not written to.
            using (new FileStream(running, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                Updater.Swap(running, download);
            Check(
                "the new file takes the running one's place, which is kept until the next start",
                File.ReadAllBytes(running).SequenceEqual(newer) && File.Exists(running + ".old") && !File.Exists(download)
            );

            // The new file can't be put in place: the old one goes back.
            var missing = Path.Combine(folder, "missing.exe");
            var threw = false;
            try
            {
                Updater.Swap(running, missing);
            }
            catch (IOException)
            {
                threw = true;
            }
            Check("if the new file can't be put in place, the old one stays", threw && File.ReadAllBytes(running).SequenceEqual(newer));
        }
        finally
        {
            Directory.Delete(folder, true);
        }

        var state = new UpdateState();
        Check("nothing shows in the top bar when WAWP is up to date", state.Chip is null && !state.CanAct);
        state.Set(UpdateStep.Downloading, new Version(1, 11, 0));
        Check("the top bar says when an update is downloading", state.Chip == "Updating to 1.11.0…" && !state.CanAct);
        state.Set(UpdateStep.Ready, new Version(1, 11, 0));
        Check("and offers a restart once it's in place", state.Chip == "Restart to update" && state.CanAct);
    }

    // WAWP used to be NOWT: its first start brings over NOWT's settings (WAWP/Helpers/FromNowt.cs).
    private static void FromNowtSettings()
    {
        var company = Path.Combine(Path.GetTempPath(), "wawp-checks-" + Guid.NewGuid().ToString("N"));
        try
        {
            Check("with no NOWT settings there's nothing to bring over", FromNowt.NewestOldSettings(company) is null);
            var older = Path.Combine(company, "NOWT_Path_a", "1.0.0.0", "user.config");
            var newer = Path.Combine(company, "NOWT_Url_b", "1.0.0.0", "user.config");
            Directory.CreateDirectory(Path.GetDirectoryName(older)!);
            Directory.CreateDirectory(Path.GetDirectoryName(newer)!);
            const string config =
                "<configuration><userSettings><NOWT.Properties.Settings><setting name=\"Language\"><value>fr</value></setting></NOWT.Properties.Settings></userSettings></configuration>";
            File.WriteAllText(older, "old");
            File.WriteAllText(newer, config);
            File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddDays(-3));
            Check("NOWT's most recently saved settings are the ones brought over", FromNowt.NewestOldSettings(company) == newer);

            var target = Path.Combine(company, "WAWP_Path_c", "1.0.0.0", "user.config");
            FromNowt.CopyIfMissing(newer, target, text => text.Replace("NOWT.Properties.Settings", "WAWP.Properties.Settings"));
            var copied = File.ReadAllText(target);
            Check(
                "they're filed under WAWP's name, so WAWP reads them",
                copied.Contains("<WAWP.Properties.Settings>") && copied.Contains("<value>fr</value>") && !copied.Contains("NOWT")
            );
            File.WriteAllText(target, "WAWP's own");
            FromNowt.CopyIfMissing(newer, target, text => text);
            Check("settings WAWP already has are never overwritten", File.ReadAllText(target) == "WAWP's own");
        }
        finally
        {
            Directory.Delete(company, true);
        }
    }

    // Riot's party answer, as RestSharp reads it, with matchmaking details Riot has changed.
    // Who queued together. Presences only show your friends' parties; the rest are worked out
    // from each player's latest match, whose party id carries over from match to match.
    // Agent select is followed live; a match being played is only watched, through the Riot
    // client on this PC, for going back to the menus.
    private static void FollowingTheMatch()
    {
        static MatchScore Score(string json) =>
            System.Text.Json.JsonSerializer.Deserialize<PresencesPrivate>(json).EffectiveScore;
        Check("a missing score is different from a new match",
            Score("{}") == null && Score("""{"partyOwnerMatchScoreAllyTeam":4}""") == null &&
            Score("""{"partyOwnerMatchScoreAllyTeam":0,"partyOwnerMatchScoreEnemyTeam":0}""") == new MatchScore(0, 0));
        Check("the local player's score takes priority and counts overtime",
            Score("""{"partyOwnerMatchScoreAllyTeam":0,"partyOwnerMatchScoreEnemyTeam":0,"matchPresenceData":{"matchScoreAllyTeam":14,"matchScoreEnemyTeam":12}}""")
            is { Ours: 14, Theirs: 12, Total: "26 rounds" });

        Check(
            "where the game is, from the Riot client's own state",
            LiveMatch.StateOf("PREGAME") == LiveMatch.GameState.AgentSelect
                && LiveMatch.StateOf("INGAME") == LiveMatch.GameState.InGame
                && LiveMatch.StateOf("MENUS") == LiveMatch.GameState.Menus
                && LiveMatch.StateOf("menus") == LiveMatch.GameState.Menus
                && LiveMatch.StateOf(null) == LiveMatch.GameState.Unknown
                && LiveMatch.StateOf("") == LiveMatch.GameState.Unknown
        );

        // The map list is the game data's (WAWP_CHECKS_GAME_DATA is its ValAPI folder).
        var gameData = Environment.GetEnvironmentVariable("WAWP_CHECKS_GAME_DATA");
        if (string.IsNullOrEmpty(gameData) || !File.Exists(Path.Combine(gameData, "maps.json")))
        {
            Console.WriteLine("SKIP  the map from agent select (no game data here)");
            return;
        }
        var samples = Constants.LocalAppDataPath;
        Constants.LocalAppDataPath = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(gameData));
        try
        {
            AgentSelectMap();
        }
        finally
        {
            Constants.LocalAppDataPath = samples;
        }
    }

    private static void AgentSelectMap()
    {
        var info = new MatchDetails();
        var shown = LiveMatch.ShowMapAsync(info, "/Game/Maps/Ascent/Ascent").GetAwaiter().GetResult();
        Check(
            "agent select's map path shows the map's name and picture",
            shown && info.Map == "Ascent" && info.MapImage is not null && info.MapTallImage is not null,
            info.Map
        );
        var before = info.Map;
        Check(
            "an unknown or missing map path leaves the map as it was",
            !LiveMatch.ShowMapAsync(info, "/Game/Maps/Nowhere/Nowhere").GetAwaiter().GetResult()
                && !LiveMatch.ShowMapAsync(info, null).GetAwaiter().GetResult()
                && info.Map == before
        );
    }

    private static void Parties()
    {
        var now = DateTimeOffset.UtcNow;
        var trio = Guid.NewGuid();
        Player Someone(string team, Guid party, string matchId, Guid known = default) =>
            new()
            {
                TeamId = team,
                PlayerUiData = new PlayerUIData { Puuid = Guid.NewGuid(), PartyUuid = known },
                LatestMatch = new LatestMatchInfo(matchId, party, now.AddMinutes(-40), 50)
            };

        // One of the trio played a match without the other two since.
        var players = new List<Player>
        {
            Someone("Blue", trio, "m1"),
            Someone("Blue", trio, "m1"),
            Someone("Blue", trio, "m2"),
            Someone("Blue", Guid.NewGuid(), "m3"),
            Someone("Red", trio, "m1")
        };
        RecentMatches.InferParties(players);
        LiveMatch.AddPlayerParties(players);
        Check(
            "a trio is found even when one of them played a match without the others",
            players.Take(3).All(p => p.PlayerUiData.PartyUuid == trio && p.PlayerUiData.PartyLabel == "Trio")
                && players[3].PlayerUiData.PartyLabel is null,
            string.Join(", ", players.Select(p => p.PlayerUiData.PartyLabel ?? "-"))
        );
        Check(
            "a player on the other team isn't put in the party",
            players[4].PlayerUiData.PartyUuid == Guid.Empty && players[4].PlayerUiData.PartyLabel is null
        );
        Check(
            "the trio shares one colour",
            players.Take(3).Select(p => p.PlayerUiData.PartyColour).Distinct().Count() == 1
                && players[0].PlayerUiData.PartyColour != "Transparent"
        );

        // Two friends whose party shows in their presence, and a third who isn't a friend.
        var friends = Guid.NewGuid();
        var mixed = new List<Player>
        {
            Someone("Blue", trio, "m1", friends),
            Someone("Blue", trio, "m1", friends),
            Someone("Blue", trio, "m1")
        };
        RecentMatches.InferParties(mixed);
        LiveMatch.AddPlayerParties(mixed);
        Check(
            "a stranger in your friends' party joins it",
            mixed.All(p => p.PlayerUiData.PartyUuid == friends && p.PlayerUiData.PartyLabel == "Trio")
        );
        // Further back: parties found in any match teammates share in their last 20, as
        // Tracker's overlay finds them in the last 25.
        Player Plain(string team) =>
            new() { TeamId = team, PlayerUiData = new PlayerUIData { Puuid = Guid.NewGuid() } };
        var a = Plain("Blue");
        var b = Plain("Blue");
        var c = Plain("Blue");
        var d = Plain("Blue");
        var e = Plain("Red");
        var lineup = new List<Player> { a, b, c, d, e };
        Guid Id(Player p) => p.PlayerUiData.Puuid;
        var histories = new Dictionary<Guid, List<string>>
        {
            [Id(a)] = new() { "a1", "a2", "old", "x" },
            [Id(b)] = new() { "b1", "old", "b2" },
            [Id(c)] = new() { "c1", "x" },
            [Id(d)] = new() { "d1" },
            [Id(e)] = new() { "old", "e1" }
        };
        var duo = Guid.NewGuid();
        var parties = new Dictionary<string, Dictionary<Guid, Guid>>
        {
            // a and b in one party some matches ago (e was in it, on the other team now)
            ["old"] = new() { [Id(a)] = duo, [Id(b)] = duo, [Id(e)] = duo },
            // a and c played the same match, each in their own party
            ["x"] = new() { [Id(a)] = Guid.NewGuid(), [Id(c)] = Guid.NewGuid() }
        };
        Check(
            "only matches two teammates both played are looked at, newest first",
            RecentMatches.SharedMatches(lineup, histories).SequenceEqual(new[] { "old", "x" }),
            string.Join(", ", RecentMatches.SharedMatches(lineup, histories))
        );
        var none = new Dictionary<string, Dictionary<Guid, Guid>>();
        Check("a shared match is opened only if it can tell something new",
            RecentMatches.CouldLink(lineup, histories, none, "old")
                && !RecentMatches.CouldLink(lineup, histories, parties, "old")
                && RecentMatches.CouldLink(lineup, histories, parties, "x")
                && !RecentMatches.CouldLink(lineup, histories, none, "d1"));
        RecentMatches.LinkParties(lineup, histories, parties);
        LiveMatch.AddPlayerParties(lineup);
        Check(
            "teammates in one party a few matches ago are marked as queued together",
            Id(a) != Id(b) && a.PlayerUiData.PartyUuid == duo && b.PlayerUiData.PartyUuid == duo
                && a.PlayerUiData.PartyLabel == "Duo"
        );
        Check(
            "teammates who were in the same match but different parties aren't",
            c.PlayerUiData.PartyLabel is null && d.PlayerUiData.PartyLabel is null
        );
        Check("a former partner on the other team isn't", e.PlayerUiData.PartyLabel is null);

        Check(
            "party sizes are named",
            LiveMatch.PartyLabel(1) is null && LiveMatch.PartyLabel(2) == "Duo" && LiveMatch.PartyLabel(3) == "Trio"
                && LiveMatch.PartyLabel(5) == "5-stack"
        );
    }

    // WAWP updates itself without the installer, so it keeps its own entry in Windows' apps right.
    private static void InstalledEntry()
    {
        const string key = @"Software\WAWP.Checks";
        var folder = Path.Combine(Path.GetTempPath(), "wawp-installed");
        var exe = Path.Combine(folder, "WAWP.exe");
        try
        {
            using (var entry = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key))
            {
                entry.SetValue("InstallLocation", folder + Path.DirectorySeparatorChar);
                entry.SetValue("DisplayVersion", "1.11.0");
                entry.SetValue("DisplayIcon", "missing.ico");
            }
            Check("a copy in another folder leaves the installed one's entry alone",
                !InstallEntry.Update(key, Path.Combine(Path.GetTempPath(), "WAWP.exe"), "2.0.0"));
            var updated = InstallEntry.Update(key, exe, "1.23.1");
            using var now = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key);
            Check("after an update, Windows' apps list shows the new version and icon",
                updated && (string)now.GetValue("DisplayIcon") == exe && (string)now.GetValue("DisplayName") == "WAWP 1.23.1"
                && !InstallEntry.Update(key, exe, "1.23.1"));
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false); }
    }

    // Riot's details of a match that isn't ranked have no ranks, so WAWP's own lookup fills them.
    private static void PastRanks()
    {
        Guid me = Guid.NewGuid(), them = Guid.NewGuid(), act = Guid.NewGuid(), before = Guid.NewGuid();
        RecentMatch Game(string queue, Guid season, int tier) => RecentMatches.ParseCard(me, Guid.NewGuid().ToString(),
            System.Text.Json.JsonSerializer.Serialize(new
            {
                matchInfo = new { queueID = queue, seasonId = season },
                players = new[] {
                    new { subject = me, teamId = "Red", competitiveTier = tier, stats = new { kills = 15 } },
                    new { subject = them, teamId = "Blue", competitiveTier = tier, stats = new { kills = 9 } } },
                teams = new[] { new { teamId = "Blue", won = false }, new { teamId = "Red", won = true } }
            }));
        var swift = Game("swiftplay", act, 0);
        Check("a rank that isn't loaded yet isn't called unranked",
            swift.Leaderboard().Players.All(p => p is { Rank: "—", Peak: "—" }));
        RecentMatches.NoteRank(me, new RankData { Tiers = new[] { 14, 18, 0, 0 }, PeakTier = 20, PeakAct = "S25 A1" }, new[] { act, before, Guid.Empty, Guid.Empty });
        RecentMatches.NoteRank(them, new RankData(), new[] { act, before, Guid.Empty, Guid.Empty });
        foreach (var queue in new[] { "swiftplay", "unrated", "spikerush", "deathmatch", "hurm", "ggteam", "" })
            Check($"past {(queue == "" ? "custom" : queue)} games show rank and peak",
                Game(queue, act, 0).Leaderboard().Players.Single(p => p.You) is { Tier: 14, PeakTier: 20, PeakAct: "S25 A1" });
        Check("a game from the act before shows that act's rank",
            Game("swiftplay", before, 0).Leaderboard().Players.Single(p => p.You).Tier == 18);
        Check("a ranked game keeps the rank they had in it",
            Game("competitive", act, 16).Leaderboard().Players.Single(p => p.You) is { Tier: 16, PeakTier: 20 });
        Check("a player who never ranked says so",
            swift.Leaderboard().Players.Single(p => !p.You) is { Rank: "Unranked", Peak: "—" });
    }

    // The lobby starts loading a match, agent select wants it too, and the lobby goes away.
    private static void SharedLoads()
    {
        var loads = new System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<System.Threading.Tasks.Task<string>>>();
        var lobbyOpen = true;
        var sent = 0;
        var gate = new System.Threading.Tasks.TaskCompletionSource();
        Func<System.Threading.Tasks.Task<string>> Load(Func<bool> active) => async () =>
        {
            await gate.Task.ConfigureAwait(false);
            if (!active()) throw new OperationCanceledException();
            sent++;
            return "match";
        };
        bool Lobby() => lobbyOpen;
        bool Picks() => true;
        var lobby = RecentMatches.ShareAsync(loads, "m", Load(Lobby), Lobby);
        var picks = RecentMatches.ShareAsync(loads, "m", Load(Picks), Picks);
        lobbyOpen = false;
        gate.SetResult();
        var finished = System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { lobby, picks }, 5000);
        Check("agent select still gets a match the lobby stopped loading",
            finished && lobby.Result is null or "match" && picks.Result == "match" && sent == 1);
    }

    private static void PartyLoads()
    {
        const string json =
            "{\"ID\":\"6a1e8e0c-3a35-4f5c-9a45-2f0d1d9c3b11\",\"Members\":[],"
            + "\"MatchmakingData\":{\"QueueID\":\"competitive\",\"PreferredGamePods\":[],\"SkillDisparityRRPenalty\":0.75},"
            + "\"Invites\":null}";
        try
        {
            var party = System.Text.Json.JsonSerializer.Deserialize<PartyResponse>(
                json,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
            );
            Check("a party loads whatever Riot puts in its matchmaking details", party is not null);
        }
        catch (Exception e)
        {
            Check("a party loads whatever Riot puts in its matchmaking details", false, e.Message);
        }
    }

    // Ranks and RR can't change during a match, so they're asked for once a match.
    private static void OncePerMatch()
    {
        var rank = "https://pd.na.a.pvp.net/mmr/v1/players/" + Guid.NewGuid();
        var other = "https://shared.na.a.pvp.net/content-service/v3/content";
        var earlier = new RestSharp.RestResponse(new RestSharp.RestRequest());
        Constants.UrlToBody[rank] = (DateTime.UtcNow - TimeSpan.FromMinutes(5), earlier);
        Constants.UrlToBody[other] = (DateTime.UtcNow, earlier);
        var again = Login
            .DoCachedRequestAsync(RestSharp.Method.Get, rank, false, maxAge: Login.PlayerDataAge)
            .GetAwaiter()
            .GetResult();
        Check("a rank loaded 5 minutes ago isn't asked for again in the same match", ReferenceEquals(again, earlier));
        Login.ForgetPlayerData();
        Check(
            "ranks and RR are asked for again once the match ends",
            !Constants.UrlToBody.ContainsKey(rank) && Constants.UrlToBody.ContainsKey(other)
        );
        Constants.UrlToBody.TryRemove(other, out _);
    }

    private static void RateLimitPause()
    {
        string Pd(string path) => "https://pd.na.a.pvp.net/" + path.Replace("{id}", Guid.NewGuid().ToString());
        var rrHistory = Pd("mmr/v1/players/{id}/competitiveupdates?startIndex=0&endIndex=10&queue=competitive");
        var rank = Pd("mmr/v1/players/{id}");
        var matchHistory = Pd("match-history/v1/history/{id}?startIndex=0&endIndex=20");
        Check("nothing is held before Riot limits requests", !RateLimit.Holds(rrHistory) && !RateLimit.Active);
        RestSharp.RestResponse Refusal(int? retryAfter = null) =>
            new(new RestSharp.RestRequest())
            {
                StatusCode = System.Net.HttpStatusCode.TooManyRequests,
                Headers = retryAfter is { } seconds
                    ? new[]
                    {
                        new RestSharp.HeaderParameter(
                            "Retry-After",
                            seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        )
                    }
                    : null
            };
        Check("Riot's refusal is noted", RateLimit.Note(Refusal(), rrHistory));
        Check("every player's RR history waits out the pause", RateLimit.Holds(Pd("mmr/v1/players/{id}/competitiveupdates")));
        Check(
            "ranks and match history keep loading while RR history waits",
            !RateLimit.Holds(rank) && !RateLimit.Holds(matchHistory) && !RateLimit.Holds(Pd("match-details/v1/matches/{id}"))
        );
        Check(
            "match and agent select lookups keep going",
            !RateLimit.Holds("https://glz-na-1.na.a.pvp.net/core-game/v1/players/x")
                && !RateLimit.Holds("https://127.0.0.1:1234/chat/v4/presences")
        );
        Check("the match view says RR history waits", RateLimit.Waiting == "RR history", RateLimit.Waiting ?? "nothing named");
        Check(
            "agent select and the match are each one kind of request",
            RateLimit.Kind("https://glz-na-1.na.a.pvp.net/pregame/v1/matches/" + Guid.NewGuid()) == "pregame"
                && RateLimit.Kind("https://glz-na-1.na.a.pvp.net/pregame/v1/players/" + Guid.NewGuid()) == "pregame"
                && RateLimit.Kind("https://glz-na-1.na.a.pvp.net/core-game/v1/players/x") == "core-game"
                && RateLimit.Kind("https://glz-na-1.na.a.pvp.net/parties/v1/parties/x") is null
                && RateLimit.Kind("https://127.0.0.1:1234/chat/v4/presences") is null
        );
        Check("the pause lasts a minute when Riot doesn't say", RateLimit.SecondsLeft is > 55 and <= 60, $"{RateLimit.SecondsLeft}s");

        Constants.Region = "na";
        Constants.AccessToken = Constants.EntitlementToken = Constants.Version = "sample";
        var history = LiveMatch.GetMatchHistoryAsync(Guid.NewGuid()).GetAwaiter().GetResult();
        Check("RR history Riot refuses loads again once the pause ends", history.Refused);
        var held = RateLimit.Held(new RestSharp.RestRequest());
        Check(
            "a held request reads as Riot's refusal",
            !held.IsSuccessful && held.StatusCode == System.Net.HttpStatusCode.TooManyRequests
        );

        RateLimit.Note(Refusal(retryAfter: 30), rank);
        Check("ranks wait as long as Riot asks", RateLimit.Holds(rank) && !RateLimit.Holds(matchHistory));
        Check("with two kinds waiting, the match view names neither", RateLimit.Waiting is null, RateLimit.Waiting);

        // Agent select is read every 2 seconds: if Riot refuses one, none is sent until it may be.
        var picks = "https://glz-na-1.na.a.pvp.net/pregame/v1/matches/" + Guid.NewGuid();
        RateLimit.Note(Refusal(retryAfter: 20), picks);
        Check(
            "agent select scans pause while Riot limits them",
            RateLimit.Holds(picks)
                && RateLimit.Holds("https://glz-na-1.na.a.pvp.net/pregame/v1/players/" + Guid.NewGuid())
                && !RateLimit.Holds("https://glz-na-1.na.a.pvp.net/core-game/v1/players/x")
        );
        Check("the match view names it", RateLimit.Describe("pregame") == "agent select");
    }
}
