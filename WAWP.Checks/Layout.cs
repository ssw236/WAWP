using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WAWP.Controls;
using WAWP.Helpers;
using WAWP.Objects;
using WAWP.ViewModels;

namespace WAWP.Checks;

// Renders the match view, the lobby and the settings with sample players and checks their
// layout. The players are a table: in each row the name, rank, figures, last 5 matches and
// skins sit side by side without running into each other, and line up with the column names
// above them; the whole table fits the window and stays readable. Your team is listed first,
// each team's average rank shows beside its name, and the line explaining the badges lists
// only the badges in the match. In the banner the match's description and the buttons stay
// clear of each other, the side shows during agent select, and the rate limit notice shows.
public static class Layout
{
    private enum Variant
    {
        InMatch,
        AgentSelect,
        LongModeName
    }

    private const double Slack = 0.5;
    private const string Background = "#0B0C10";

    // Isolated from screenshots and the Riot client. Measure a fully populated board.
    public static void ProfileMatch()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadAppResources(app);
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        Measure("runtime");
        var home = new HomeViewModel { ValorantOk = true, AccountOk = true, MatchOk = false,
            PlayerList = SamplePlayers("LAST 5 RANKED", true, true).Take(5).ToList() };
        var match = SampleMatch(Variant.InMatch, loaded: true);
        var refs = new List<WeakReference>();
        for (int i = 0; i < 3; i++)
        {
            refs.Add(ProfileView(new Views.Home { DataContext = home }, "lobby"));
            refs.Add(ProfileView(new Views.Match { DataContext = match }, "match"));
            Measure("detached");
            Console.WriteLine($"Previous views still alive: {refs.Count(w => w.IsAlive)}/{refs.Count}");
        }
        // Let WPF finish pending animation and layout work for the last pair.
        System.Threading.Thread.Sleep(400);
        Measure("settled");
        Console.WriteLine($"Views still alive after settling: {refs.Count(w => w.IsAlive)}/{refs.Count} " +
            string.Join(", ", refs.Select((w, i) => w.IsAlive ? $"{i/2+1}: {w.Target?.GetType().Name}" : "").Where(s => s != "")));
        if (refs.Count(w => w.IsAlive) > 2) throw new InvalidOperationException("Detached pages accumulated across cycles.");
        GC.KeepAlive(home);
        GC.KeepAlive(match);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference ProfileView(FrameworkElement view, string stage)
    {
        var host = LaidOut(view, 1284, 728);
        var frame = new RenderTargetBitmap(1284, 728, 96, 96, PixelFormats.Pbgra32);
        frame.Render(host);
        Measure(stage);
        host.Children.Clear();
        view.DataContext = null;
        host.UpdateLayout();
        GC.KeepAlive(host);
        GC.KeepAlive(frame);
        return new WeakReference(view);
    }

    private static void Measure(string stage)
    {
        // Test process only. Drain WPF's deferred cleanup and collect unreachable objects
        // so the retained graph can be compared across otherwise identical iterations.
        for (var i = 0; i < 2; i++)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var committed = GC.GetGCMemoryInfo().TotalCommittedBytes;
        const double mib = 1048576;
        Console.WriteLine($"{stage}: resident {process.WorkingSet64/mib:F1}, private {process.PrivateMemorySize64/mib:F1}, managed live {GC.GetTotalMemory(false)/mib:F1}, GC committed {committed/mib:F1}, other private {(process.PrivateMemorySize64-committed)/mib:F1} MiB");
    }

    public static void Run(string output, bool headless = false)
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadAppResources(app);
        CheckMapCache();
        CheckLogos();
        if (!headless) CheckTrayWindow();
        CheckPauseState();
        RenderLayouts(output);
    }

    // An image missing from the app shows as an empty gap, with no error.
    private static void CheckLogos()
    {
        foreach (var name in new[] { "logo.png", "logo-small.png", "logo.ico" })
        {
            var size = 0;
            try
            {
                using var stream = Application.GetResourceStream(new Uri($"pack://application:,,,/WAWP;component/Assets/{name}"))?.Stream;
                size = stream == null ? 0 : BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.Max(f => f.PixelWidth);
            }
            catch (IOException) { }
            Program.Check($"{name} is packed into the app", size >= 80, $"{size} px");
        }
    }

    private static void CheckPauseState()
    {
        var match = SampleMatch(Variant.InMatch, loaded: true);
        match.Paused = true;
        var view = new Views.Match { DataContext = match };
        var host = LaidOut(view, 1284, 728);
        Program.Check("restored board preserves pause without starting the timer", !match.CountTimer.IsEnabled
            && Descendants(host).OfType<System.Windows.Controls.Primitives.ToggleButton>().Any(b => b.IsChecked == true));
        Program.Check("opening a board does not allocate ten detail panels",
            Descendants(view).OfType<PlayerControl>().All(row => row.DetailsPanel == null));
    }

    private static void CheckTrayWindow()
    {
        var probe = new Window { Width = 100, Height = 80, Left = -30000, Top = -30000,
            Content = new TextBlock { Text = "Lobby" } };
        var loaded = false;
        probe.Loaded += (_, _) => loaded = true;
        Tray.StartWindow(probe, true);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Program.Check("tray startup loads the window and hides it ready to restore",
            loaded && !probe.IsVisible && probe.ShowInTaskbar && probe.ShowActivated && probe.Opacity == 1);
        probe.ShowActivated = false;
        probe.ShowInTaskbar = false;
        probe.Show();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Program.Check("restoring the window doesn't hide it again", probe.IsVisible && probe.WindowState == WindowState.Normal
            && probe.Content is TextBlock { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 });
        probe.Close();
    }

    private static void RenderLayouts(string output)
    {
        foreach (var (width, height) in new[] { (1200, 650), (1280, 720), (1536, 754), (1920, 1030) })
            Render(output, $"match-{width}x{height}", width, height, Variant.InMatch);
        foreach (var (width, height) in new[] { (1200, 650), (1536, 754), (1920, 1030) })
            Render(output, $"agent-select-{width}x{height}", width, height, Variant.AgentSelect);
        Render(output, "agent-select-attacking-1536x754", 1536, 754, Variant.AgentSelect, "Attacking");
        Render(output, "agent-select-tdm-1536x754", 1536, 754, Variant.AgentSelect, "", "hurm", "Team Deathmatch");
        Render(output, "agent-select-deathmatch-1536x754", 1536, 754, Variant.AgentSelect, "", "deathmatch", "Deathmatch");
        RenderDeathmatch(output, "match-deathmatch-1280x720", 1280, 720);
        RenderDeathmatch(output, "match-deathmatch-1920x1030", 1920, 1030);
        Render(output, "long-mode-name-1200x650", 1200, 650, Variant.LongModeName);
        foreach (var (width, height) in new[] { (1200, 650), (1280, 720), (1536, 754), (1920, 1030) })
            RenderLobby(output, $"lobby-{width}x{height}", width, height, 5);
        RenderLobby(output, "lobby-two-1536x754", 1536, 754, 2);
        RenderCustom(output, 1200, 650);
        RenderCustom(output, 1536, 754);
        RenderLobby(output, "lobby-waiting-1536x754", 1536, 754, 0);
        RenderOffline(output);
        RenderSettings(output, "settings-1536x754", 1536, 754);
        RenderSettings(output, "settings-1200x650", 1200, 650);
        RenderDetails(output, "match-details");
        RenderMapGallery(output);
        RenderOpen(output, "match-details-open-1536x1000", 1536, 1000);
        RenderOpen(output, "match-details-open-1200x650", 1200, 650);
        RenderOpen(output, "match-details-open-1284x728", 1284, 728);
    }

    // Every player for themselves: one list across the whole page, two to a line, no enemy side.
    private static void RenderDeathmatch(string output, string name, int width, int height)
    {
        var model = SampleMatch(Variant.LongModeName, loaded: true);
        model.LeftTitle = "Players";
        model.LeftPlayerList = SamplePlayers("LAST 5 DEATHMATCH", false, true)
            .Concat(SamplePlayers("LAST 5 DEATHMATCH", false, true).Skip(1)).Take(14).ToList();
        model.RightPlayerList = new List<Player>();
        model.Match.GameMode = "Deathmatch";
        var view = new Views.Match { DataContext = model };
        var host = LaidOut(view, width, height);
        var rows = Descendants(view).OfType<PlayerControl>().Where(r => r.ActualHeight > 0).Select(r => On(view, r)).ToList();
        Program.Check($"{name}: all 14 players show two to a line, inside the window",
            rows.Count == 14 && rows.Select(r => Math.Round(r.Left)).Distinct().Count() == 2
                && rows.All(r => r.Left >= 0 && r.Right <= width + Slack && r.Bottom <= height + Slack),
            $"{rows.Count} rows, lowest at {rows.Max(r => r.Bottom):0} of {height}");
        Program.Check($"{name}: no enemy side", view.FindName("RightBoard") is TeamBoard { ActualHeight: < 1 });
        Save(output, name, host, width, height);
    }

    // Clicking a player opens more about them under their row: a summary (the RR their last 5
    // gave in all, the agents they played, their past acts, why they have badges) beside their
    // last 5 as cards, side by side and inside the strip, with nothing cut off.
    private static void RenderOpen(string output, string name, int width, int height)
    {
        var view = new Views.Match { DataContext = SampleMatch(Variant.InMatch, loaded: true) };
        var host = LaidOut(view, width, height);
        if (width == 1536)
        {
            var overview = new Views.Match { DataContext = view.DataContext };
            Save(output, "match-loaded", LaidOut(overview, width, 754), width, 754);
        }
        var filled = On(view, (FrameworkElement)view.FindName("Board"));
        Program.Check($"{name}: the page fills the window", filled.Height >= (height - 24) * 0.97, $"{filled.Height:0} of {height}px");
        var row = Descendants(view).OfType<PlayerControl>().First(r => r.ActualHeight > 0);
        var initial = On(view, row);
        Program.Check($"{name}: peak rank includes a compact icon",
            row.FindName("PeakIcon") is Image { ActualWidth: 22, ActualHeight: 22, Source: not null });
        row.Expanded = true;
        host.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        host.UpdateLayout();
        Save(output, name, host, width, height);

        var details = row.DetailsPanel;
        Program.Check($"{name}: opening details preserves zoom and position", initial == On(view, row));
        var strip = On(view, details);
        var rowBox = On(view, (FrameworkElement)row.FindName("Row"));
        Program.Check(
            $"{name}: a click opens their details right under their row",
            details is { ActualHeight: > 100 } && strip.Top >= rowBox.Bottom - Slack && strip.Top <= rowBox.Bottom + 4
        );
        var board = On(view, (FrameworkElement)view.FindName("Banner"));
        var inner = On(view, (FrameworkElement)details.FindName("Strip"));
        Program.Check($"{name}: their details span both teams, and their row is marked as open",
            Math.Abs(inner.Left - board.Left) <= Slack && Math.Abs(inner.Right - board.Right) <= Slack
                && Descendants(view).OfType<PlayerControl>().Count(r => r.FindName("OpenEdge") is Plate { Visibility: Visibility.Visible }) == 1
                && row.FindName("OpenEdge") is Plate { Visibility: Visibility.Visible });
        // A short band, so the rest of the table stays in view.
        Program.Check($"{name}: their details are compact, no taller than a row in a tall window",
            details.ActualHeight <= Math.Max(150, row.ActualHeight + row.Margin.Bottom + Slack), $"{details.ActualHeight:0}px tall");
        var cards = Descendants((DependencyObject)details.FindName("MatchCards")).OfType<ContentPresenter>()
            .Select(c => On(view, c)).ToList();
        Program.Check($"{name}: each in-game card has a scoreboard button",
            Descendants((DependencyObject)details.FindName("MatchCards")).OfType<Button>()
                .Count(b => b.DataContext is RecentMatch && b.ActualWidth > 0 && b.ActualHeight > 0) == 5);
        Program.Check(
            $"{name}: their last 5 show as cards side by side, inside the strip",
            cards.Count == 5
                && cards.Zip(cards.Skip(1)).All(p => p.First.Right <= p.Second.Left + Slack)
                && cards.All(c => Inside(strip, c)),
            $"{cards.Count} cards"
        );
        var summary = (FrameworkElement)details.FindName("Summary");
        Program.Check(
            $"{name}: the summary sits left of the cards",
            summary is { ActualWidth: > 0 } && cards.Count > 0 && On(view, summary).Right <= cards[0].Left + Slack
        );
        Program.Check(
            $"{name}: the summary shows the RR their last 5 gave in all, and the agents they played",
            details.FindName("RrTotalText") is TextBlock { Text: "+24 RR", ActualWidth: > 0 }
                && details.MostPlayed is { Count: > 0 }
                && Descendants((DependencyObject)details.FindName("MostPlayedList")).OfType<Image>().Count(i => i.ActualWidth > 0) == details.MostPlayed.Count,
            (details.FindName("RrTotalText") as TextBlock)?.Text
        );
        var cut = Descendants(details)
            .OfType<TextBlock>()
            .Where(t => t.ActualWidth > 0 && t.TextTrimming == TextTrimming.None && t.TextWrapping == TextWrapping.NoWrap
                && NaturalWidth(t) > t.ActualWidth + 1)
            .Select(t => t.Text)
            .ToList();
        Program.Check(
            $"{name}: their skins show in the details",
            details.FindName("SkinsSection") is FrameworkElement { ActualHeight: > 0 } skins && Inside(strip, On(view, skins))
        );
        Program.Check($"{name}: nothing in the details is cut off", cut.Count == 0, string.Join(", ", cut.Take(4)));
        row.Expanded = false;
        host.UpdateLayout();
        Program.Check($"{name}: a second click closes them", !row.Expanded && initial == On(view, row));
        var last = Descendants(view).OfType<PlayerControl>().Last(r => r.ActualHeight > 0);
        last.Expanded = true;
        host.UpdateLayout();
        Program.Check($"{name}: bottom details open above the row without zooming",
            On(view, last.DetailsPanel).Bottom <= On(view, last).Top + Slack && initial == On(view, row));
        last.Expanded = false;
    }

    // Agent select on every map: WAWP_CHECKS_MAP_GALLERY names a folder of the maps' tall pictures,
    // named by map ID as WAWP keeps them; their names and wide pictures come from the game data in
    // WAWP_CHECKS_GAME_DATA. Sides alternate so both show.
    private static void RenderMapGallery(string output)
    {
        var folder = Environment.GetEnvironmentVariable("WAWP_CHECKS_MAP_GALLERY");
        var data = Environment.GetEnvironmentVariable("WAWP_CHECKS_GAME_DATA");
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder) || string.IsNullOrEmpty(data))
            return;
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var maps = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "maps.json"))))
            foreach (var map in maps.RootElement.EnumerateObject())
                if (map.Value.TryGetProperty("UUID", out var id) && map.Value.TryGetProperty("Name", out var n))
                    names[id.ToString()] = n.GetString();
        var i = 0;
        foreach (var tall in Directory.GetFiles(folder, "*.webp").Concat(Directory.GetFiles(folder, "*.png")).OrderBy(p => p))
        {
            var id = Path.GetFileNameWithoutExtension(tall);
            if (!names.TryGetValue(id, out var name))
                continue;
            Render(output, $"map-{name.Replace(' ', '-').ToLowerInvariant()}", 1536, 754, Variant.AgentSelect,
                i++ % 2 == 0 ? "Attacking" : "Defending",
                tweak: vm =>
                {
                    vm.Match.Map = name;
                    vm.Match.MapTallImage = new Uri(tall);
                    vm.Match.MapImage = ValApi.MapArtwork(Guid.Parse(id), data) ?? new Uri(tall);
                });
        }
    }

    // A name's #tag lights up with it when hovered: its style follows the hover of the link it's
    // in. The same lookup the style uses has to find that link, or the tag would stay grey.
    private static void CheckTagFollowsLink(string name, FrameworkElement view)
    {
        var tags = Descendants(view)
            .OfType<TextBlock>()
            .SelectMany(t => t.Inlines.OfType<Hyperlink>())
            .SelectMany(h => h.Inlines.OfType<Run>().Where(r => r.Style == Application.Current.Resources["NameTag"]))
            .ToList();
        // Bindings resolve once the dispatcher catches up, so set them all, wait, then look.
        var expressions = tags
            .Select(tag => BindingOperations.SetBinding(
                tag,
                FrameworkContentElement.TagProperty,
                new Binding(nameof(Hyperlink.IsMouseOver)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Hyperlink), 1) }
            ) as BindingExpression)
            .ToList();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var found = expressions.Count(x => x?.ResolvedSource is Hyperlink);
        foreach (var tag in tags)
            BindingOperations.ClearBinding(tag, FrameworkContentElement.TagProperty);
        Program.Check(
            $"{name}: each name's tag lights up with the name when hovered",
            tags.Count > 0 && found == tags.Count,
            $"{found} of {tags.Count} tags follow their link"
        );
    }

    // What clicking a player opens: their last 5 matches, one per line, every figure showing in
    // full.
    private static void RenderDetails(string output, string name)
    {
        var player = SamplePlayers("LAST 5 RANKED", showRr: true)[0];
        var details = new RecentMatchesPanel(player);
        const int width = 720, height = 520;
        var host = LaidOut(details, width, height);
        var matches = (ItemsControl)details.FindName("Matches");
        var lines = matches is null
            ? 0
            : Enumerable.Range(0, matches.Items.Count)
                .Count(i => matches.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement { ActualHeight: > 0 });
        Program.Check($"{name}: all ranked rows open scoreboards", Descendants(details).OfType<Button>()
            .Count(b => b.DataContext is RecentMatch && b.ActualWidth > 500) == 5);
        Program.Check($"{name}: all 5 matches show, one per line", lines == 5, $"{lines} shown");
        var cut = Descendants(details)
            .OfType<TextBlock>()
            .Where(t => t.ActualWidth > 0 && t.TextWrapping == TextWrapping.NoWrap && NaturalWidth(t) > t.ActualWidth + 1)
            .Select(t => t.Text)
            .ToList();
        Program.Check($"{name}: nothing in it is cut off", cut.Count == 0, string.Join("; ", cut.Take(3)));
        var panel = On(details, (FrameworkElement)VisualTreeHelper.GetChild(details, 0));
        Program.Check(
            $"{name}: it fits in a small window",
            panel.Right <= width + Slack && panel.Bottom <= height + Slack,
            $"{panel.Width:0}x{panel.Height:0}"
        );
        Save(output, name, host, width, height);
    }

    // The lobby: your party as a table, each with their last 5 ranked matches as in a match, or
    // what WAWP is waiting for when there's no party to show.
    private static void CheckMapCache()
    {
        var root = Constants.LocalAppDataPath;
        var id = Guid.NewGuid();
        var path = Path.Combine(root, "ValAPI", "mapsimg", id + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (var sample = new SkiaSharp.SKBitmap(3840, 2160))
        {
            sample.Erase(SkiaSharp.SKColors.CadetBlue);
            using var png = sample.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            using var file = File.Create(path);
            png.SaveTo(file);
        }
        MapImages.Migrate();
        var uri = ValApi.MapArtwork(id);
        Program.Check("4K artwork becomes a verified 1080p WebP",
            uri?.LocalPath == Path.ChangeExtension(path, ".webp") && !File.Exists(path) && MapImages.Available(uri.LocalPath));
        var frame = MapImages.Read(uri, 260, 146);
        Program.Check("map card holds only a small frozen bitmap",
            frame is { IsFrozen: true, PixelWidth: > 0 and <= 260, PixelHeight: > 0 and <= 146 });
        Program.Check("incomplete update preserves good artwork", !MapImages.Store(id, new byte[3], null)
            && MapImages.Available(uri.LocalPath));
        File.Delete(Path.ChangeExtension(path, ".webp"));
    }

    private static void RenderOffline(string output)
    {
        var prior = Constants.Ppuuid;
        var root = Constants.LocalAppDataPath;
        var file = Path.Combine(root, "recent-games.json");
        try
        {
            var id = Constants.Ppuuid = Guid.NewGuid();
            var names = new[] { "Haven", "Ascent", "Bind", "Lotus", "Pearl" };
            var art = Path.Combine(root, "ValAPI", "mapsimg");
            Directory.CreateDirectory(art);
            var data = Environment.GetEnvironmentVariable("WAWP_CHECKS_GAME_DATA");
            var maps = data != null && File.Exists(Path.Combine(data, "maps.json"))
                ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, ValMap>>(File.ReadAllText(Path.Combine(data, "maps.json")))
                : new Dictionary<string, ValMap>();
            for (var i = 0; i < names.Length; i++)
            {
                var map = maps.Values.FirstOrDefault(m => m.Name == names[i]);
                var source = map == null ? null : ValApi.MapArtwork(map.UUID, data)?.LocalPath;
                if (!File.Exists(source)) source = Path.Combine(root, "map.png");
                File.Copy(source, Path.Combine(art, SampleFiles.AgentId(i) + Path.GetExtension(source)), true);
            }
            var games = names.Select((map, i) => new SavedGame(DateTimeOffset.Now.AddHours(-i - 1),
                i == 2 ? "Swiftplay" : "Ranked", SampleFiles.AgentId(i), map, SampleFiles.AgentId(i),
                SampleFiles.AgentNames[i], i % 2 == 0 ? "Win" : "Loss", i == 2 ? "5-2" : i % 2 == 0 ? "13-9" : "7-13",
                "19/14/7", "226", "24%", i == 2 ? null : i % 2 == 0 ? "+18" : "-15")).ToList();
            var other = Guid.NewGuid();
            Program.Check("cached IDs are scoped to a single player in one match",
                SavedPlayer.KeyFor("a", id) != SavedPlayer.KeyFor("a", other)
                && SavedPlayer.KeyFor("a", id) != SavedPlayer.KeyFor("b", id));
            var resolved = Login.MatchNames(new[] { id, other }, new[]
            {
                new NameServiceResponse { Subject = other, GameName = "Player Two", TagLine = "NA1" }
            });
            Program.Check("name lookups match subjects even when entries are missing", resolved[0] == null && resolved[1] == "Player Two#NA1");
            var rounds = "WWLLWLWWWLLW" + "LLWWLWWLWW";
            var teams = new[] { "Blue", "Red" };
            Program.Check("round results use our team across side changes and overtime",
                RecentMatches.RoundResults(new[] { "red", "Blue", "", "Red" }, "Red", teams) == "WL–W"
                && RecentMatches.RoundResults(new[] { "Red" }, "Red", new[] { "Red" }) == "");
            games[0] = games[0] with
            {
                RoundResults = RecentMatches.RoundResults(rounds.Select(r => r == 'W' ? "Blue" : "Red"), "Blue", teams),
                Players = Enumerable.Range(0, 10).Select(i => new SavedPlayer(SampleFiles.AgentId(i),
                    SampleFiles.AgentNames[i], i == 0, i < 5 ? "Your team" : "Opponents", 18 - i, 19 - i,
                    14, 7, 4972 - i * 150, 22, 3241, 24, 100)
                    { RiotId = i == 3 ? null : $"Player {i + 1}#NA1",
                      PeakTier = i == 9 ? null : Math.Min(27, 20 - i + i % 3), PeakAct = i == 9 ? null : "S26 A3",
                      Performance = new RoundTotals(22, i < 5 ? 13 : 9, 18 - i / 2, 4972 - i * 150, 560 - i * 125) }).ToList()
            };
            OfflineHistory.Save(id, games, DateTimeOffset.UtcNow);
            Constants.Ppuuid = Guid.NewGuid();
            Program.Check("another signed-in account cannot see saved games", OfflineHistory.Read() == null);
            Constants.Ppuuid = Guid.Empty;
            var saved = OfflineHistory.Read();
            Program.Check("offline matches survive restart", saved?.Games.Count == games.Count && saved.Games.Zip(games).All(pair => pair.First.SameGame(pair.Second)));
            var view = new Views.Home { DataContext = new HomeViewModel { ValorantOk = false, SavedGames = saved } };
            var host = LaidOut(view, 1200, 650);
            Program.Check("offline lobby shows five matches instead of waiting",
                view.FindName("SavedRows") is ItemsControl { Items.Count: 5, ActualHeight: > 0 }
                && view.FindName("Waiting") is FrameworkElement { ActualHeight: 0 }
                && Descendants(view).OfType<TextBlock>().Count(t => t.Text == "19/14/7" && t.ActualWidth > 0) == 5);
            Save(output, "offline", host, 1200, 650);
            Program.Check("recent card stats align with or without a WAWP score",
                Descendants(view).OfType<TextBlock>().Where(t => t.Text == "19/14/7" && t.ActualWidth > 0)
                    .Select(t => On(view, t).Top).Distinct().Count() == 1);
            // Each picture is loaded no larger than it's shown, so five of them take little memory. (Off screen, as here,
            // a tile is measured before the page is scaled.)
            var tiles = Descendants(view).OfType<MapPanel>()
                .Where(p => p.Background is ImageBrush { ImageSource: BitmapSource })
                .Select(p => (Shown: On(view, p), Width: Math.Max(p.ActualWidth, On(view, p).Width), Height: Math.Max(p.ActualHeight, On(view, p).Height), Dpi: VisualTreeHelper.GetDpi(p), Picture: (BitmapSource)((ImageBrush)p.Background).ImageSource)).ToList();
            Program.Check("all five map cards load bounded bitmaps",
                tiles.Count == 5 && tiles.All(t => t.Picture.PixelWidth <= t.Width * t.Dpi.DpiScaleX + 2
                    && t.Picture.PixelHeight <= t.Height * t.Dpi.DpiScaleY + 2),
                string.Join(", ", tiles.Select(t => $"{t.Picture.PixelWidth}x{t.Picture.PixelHeight} in {t.Shown.Width:0}x{t.Shown.Height:0}")));
            var board = (SavedScoreboard)view.FindName("Scoreboard");
            var tile = Descendants(view).OfType<Button>().First(b => b.CommandParameter is SavedGame);
            Program.Check("saved match text stays readable on dark cards", Descendants(tile).OfType<TextBlock>()
                .Any(t => t.Text == "19/14/7" && t.Foreground is SolidColorBrush b && b.Color.R > 150));
            tile.Command.Execute(tile.CommandParameter);
            host.UpdateLayout();
            var rows = Descendants(board).OfType<Button>().Where(b => b.DataContext is SavedPlayer).ToList();
            Program.Check("opening a saved game shows all players without scrolling", board.ActualWidth > 0
                && rows.Count == 10 && rows.All(b => On(view, b).Bottom <= 650 && b.ActualHeight > 0));
            var divider = On(view, (FrameworkElement)board.FindName("RoundDivider"));
            var strip = (ItemsControl)board.FindName("RoundStrip");
            Program.Check("round divider sits between teams with one result per round",
                divider.Top >= On(view, rows[4]).Bottom && divider.Bottom <= On(view, rows[5]).Top
                && strip.Items.Count == 22 && strip.Items.OfType<RoundMark>().Count(r => r.Result == 'W') == 13
                && saved.Games[0].OurScore == "13" && saved.Games[0].TheirScore == "9");
            Program.Check("saved IDs link to Tracker and hidden names stay unlinked",
                saved.Games[0].Players[0].Tracker.AbsoluteUri.EndsWith("Player%201%23NA1") && rows.Count(b => b.IsEnabled) == 9);
            Save(output, "offline-scoreboard", host, 1200, 650);
            var opponents = Descendants(board).OfType<TextBlock>().First(t => t.Text == "OPPONENTS");
            Program.Check("the round divider keeps your team, the rounds and theirs side by side",
                On(view, strip).Right <= On(view, opponents).Left && On(view, strip).Left >= divider.Left);
            var labels = Descendants(board).OfType<TextBlock>().Select(t => t.Text).ToList();
            Program.Check("the saved scoreboard ends at HS %, without the raw score",
                labels.Contains("HS %") && !labels.Contains("Score"));
            Program.Check("a saved scoreboard shows each player's rank and peak",
                saved.Games[0].Players.Count(p => p.PeakTier > 2 && Descendants(board).OfType<TextBlock>()
                    .Any(t => t.DataContext == p && t.Text == PlayerHints.TitleCase(p.Peak) && t.ActualWidth > 0)) == 9);
            var vm = (HomeViewModel)view.DataContext;
            Program.Check("post-match scoreboard restores ten match scores from disk",
                Descendants(board).OfType<ScoreBadge>().Count(b => b.ActualWidth > 0 &&
                    b.DataContext is WawpScore { SingleMatch: true }) == 10);
            foreach (var mode in new[] { "Deathmatch", "Team Deathmatch" })
            {
                vm.SelectedGame = saved.Games[0] with { Mode = mode };
                host.UpdateLayout();
                Program.Check($"{mode} scoreboard omits WAWP",
                    board.FindName("WawpHeading") is TextBlock { Visibility: Visibility.Collapsed }
                    && vm.SelectedGame.MyScore == null);
            }
            vm.CloseGameCommand.Execute(null);
            host.UpdateLayout();
            Program.Check("back returns to saved matches", vm.SelectedGame == null && tile.ActualWidth > 0);
            var testId = Guid.NewGuid();
            var main = Path.Combine(art, $"{testId}.png");
            Directory.CreateDirectory(ValApi.TallMapsFolder);
            var tall = Path.Combine(ValApi.TallMapsFolder, $"{testId}.png");
            try
            {
                File.Copy(Path.Combine(root, "gun.png"), main);
                File.Copy(Path.Combine(root, "map.png"), tall);
                Program.Check("larger tall map replaces the thumbnail", ValApi.MapArtwork(testId) == new Uri(tall));
                File.Copy(Path.Combine(root, "map.png"), main, true);
                File.Copy(Path.Combine(root, "gun.png"), tall, true);
                Program.Check("larger wide map stays in use", ValApi.MapArtwork(testId) == new Uri(main));
                File.WriteAllText(main, "partial");
                Program.Check("incomplete map falls back to the other image", ValApi.MapArtwork(testId) == new Uri(tall));
            }
            finally
            {
                File.Delete(main);
                File.Delete(tall);
            }
            var fallback = new Views.Home { DataContext = new HomeViewModel { ValorantOk = false, MapArt = games[0].Artwork } };
            var waiting = LaidOut(fallback, 1200, 650);
            Program.Check("waiting screen has no map controls",
                !Descendants((FrameworkElement)fallback.FindName("Waiting")).OfType<Button>().Any());
            Save(output, "offline-waiting", waiting, 1200, 650);
            File.WriteAllText(file, "{");
            Program.Check("damaged match history falls back safely", OfflineHistory.Read() == null);
        }
        finally
        {
            Constants.Ppuuid = prior;
            File.Delete(file);
        }
    }

    private static void RenderCustom(string output, int width, int height)
    {
        var players = SamplePlayers("LAST 5 RANKED", true);
        PartySeat Seat(Player p) => new() { Subject = p.PlayerUiData.Puuid };
        var membership = new Membership
        {
            TeamOne = players.Where((_, i) => i % 2 == 0).Select(Seat).ToArray(),
            TeamTwo = players.Where((_, i) => i % 2 != 0).Select(Seat).ToArray()
        };
        var model = new HomeViewModel { ValorantOk = true, AccountOk = true, MatchOk = false };
        model.PlayerList = players;
        Program.Check("missing membership keeps ten players visible without guessing sides",
            model.CustomGroups.Count == 2 && model.CustomGroups.All(g => g.Title == "Unassigned" && g.Count == 5));
        model.SetParty(players, membership);
        var view = new Views.Home { DataContext = model };
        var host = LaidOut(view, width, height);
        var name = $"custom-{width}x{height}";
        var rows = Descendants(view).OfType<Border>().Where(b => b.Name == "MemberRow").ToList();
        Program.Check($"{name}: all ten players fit in two columns", rows.Count == 10 && model.Lineup == null
            && rows.Select(x => x.DataContext).Distinct().Count() == 10
            && rows.All(x => x.ActualHeight > 0 && x.TranslatePoint(new Point(x.ActualWidth, x.ActualHeight), view) is var end
                && end.X <= width && end.Y <= height)
            && rows[0].TranslatePoint(default, view).X < rows[5].TranslatePoint(default, view).X);
        Save(output, name, host, width, height);
        (membership.TeamOne, membership.TeamTwo) = (membership.TeamTwo, membership.TeamOne);
        model.SetParty(players, membership);
        Program.Check($"{name}: team changes follow player IDs", model.CustomGroups[1].Seats[0] == players[0]);
        membership.TeamOne = new[] { Seat(players[1]) };
        membership.TeamTwo = new[] { Seat(players[0]) };
        membership.TeamSpectate = new[] { Seat(players[2]) };
        membership.TeamOneCoaches = new[] { Seat(players[3]) };
        membership.TeamTwoCoaches = new[] { Seat(players[4]) };
        model.SetParty(players, membership);
        Program.Check($"{name}: coaches, observers and unassigned players appear once", model.CustomGroups.Count == 6
            && model.CustomGroups.SelectMany(g => g.Seats).OfType<Player>().Distinct().Count() == 10
            && model.CustomGroups[0].Seats.OfType<OpenSeat>().Count() == 4);
        var party = new PartyResponse { CustomGameData = new() { Membership = new() { TeamOne = membership.TeamOne } } };
        Program.Check($"{name}: ordinary parties keep their seats and small customs use teams",
            LiveMatch.CustomMembership(party, null) == null &&
            LiveMatch.CustomMembership(party, new PresencesPrivate { ProvisioningFlow = "CustomGame" }) != null);
    }

    private static void RenderLobby(string output, string name, int width, int height, int partySize)
    {
        var players = SamplePlayers("LAST 5 RANKED", showRr: true).Take(partySize).ToList();
        foreach (var player in players)
        {
            player.PlayedBefore = null;
            player.SmurfHint = null;
            player.PlayerUiData.PartyColour = "Transparent";
        }
        var model = new HomeViewModel
        {
            PlayerList = partySize > 0 ? players : null,
            ValorantOk = partySize > 0,
            AccountOk = partySize > 0,
            MatchOk = false,
            RefreshTime = "12s"
        };
        var view = new Views.Home { DataContext = model };
        var host = LaidOut(view, width, height);
        var waiting = (FrameworkElement)view.FindName("Waiting");
        if (partySize > 0)
        {
            CheckCards(name, view, partySize);
            CheckTagFollowsLink(name, view);
            Program.Check($"{name}: nothing says WAWP is waiting for the game", waiting is { ActualHeight: < 1 });
        }
        else
        {
            var title = Descendants(view).OfType<TextBlock>().FirstOrDefault(t => t.Text == "VALORANT isn't running");
            Program.Check(
                $"{name}: with no game running, the lobby says what WAWP is waiting for",
                waiting is { ActualHeight: > 0 } && title is { ActualWidth: > 0 }
                    && !Descendants(view).OfType<PartyCard>().Any()
            );
        }
        var status = (FrameworkElement)view.FindName("Status");
        Program.Check(
            $"{name}: the status line shows the game, account and match",
            status is { ActualWidth: > 0 } && Descendants(status).OfType<System.Windows.Shapes.Ellipse>().Count(e => e.ActualWidth > 0) == 3
        );
        Save(output, name, host, width, height);
    }

    // The lobby's party, as in the game: a tall card each with you in the middle and the open
    // seats either side, every part inside its card, names readable, and the row fitting the
    // window at its real size.
    private static void CheckCards(string name, FrameworkElement view, int expected)
    {
        var lineup = (ItemsControl)view.FindName("Lineup");
        var cards = Descendants(view).OfType<PartyCard>().Where(c => c.ActualHeight > 0).ToList();
        Program.Check(
            $"{name}: all {expected} party members show as cards",
            cards.Count == expected,
            $"{cards.Count} found"
        );

        var seats = lineup is null
            ? new List<FrameworkElement>()
            : Enumerable.Range(0, lineup.Items.Count)
                .Select(i => lineup.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement)
                .ToList();
        var middle = seats.Count == 5 ? Descendants(seats[2]).OfType<PartyCard>().FirstOrDefault() : null;
        Program.Check(
            $"{name}: you sit in the middle with {5 - expected} open seats around",
            seats.Count == 5
                && middle?.Player?.PlayerUiData?.IsYou == true
                && seats.Count(s => !Descendants(s).OfType<PartyCard>().Any() && s.ActualHeight > 0) == 5 - expected,
            $"{seats.Count} seats"
        );

        string[] parts = { "Level", "NameBlock", "Rank", "Peak", "Past", "WawpRating", "Figures", "Last5" };
        var problems = new List<string>();
        foreach (var card in cards)
        {
            var who = card.Player?.IgnData?.PlainName ?? "?";
            Rect In(FrameworkElement e) =>
                e.TransformToAncestor(card).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            var placed = new List<(string Part, Rect At)>();
            foreach (var part in parts)
            {
                if (part == "Peak" && card.Player?.RankData?.PeakImage is null)
                    continue;
                if (card.FindName(part) is not FrameworkElement e || e.ActualWidth < 1 || e.ActualHeight < 1)
                {
                    problems.Add($"{who}: {part} doesn't show");
                    continue;
                }
                var b = In(e);
                if (b.Left < -Slack || b.Right > card.ActualWidth + Slack || b.Bottom > card.ActualHeight + Slack)
                    problems.Add($"{who}: {part} runs off the card");
                placed.Add((part, b));
            }
            // Top to bottom, each part below the one before (peak and past acts share a line).
            for (var i = 1; i < placed.Count; i++)
                if (placed[i].Part != "Past" && placed[i].At.Top < placed[i - 1].At.Bottom - Slack)
                    problems.Add($"{who}: {placed[i].Part} overlaps {placed[i - 1].Part}");
            if (placed.FirstOrDefault(p => p.Part == "Peak") is { Part: not null } peak
                && placed.FirstOrDefault(p => p.Part == "Past") is { Part: not null } past
                && peak.At.Right > past.At.Left + Slack)
                problems.Add($"{who}: peak runs into past acts");

            var shown = card.Player?.RecentStats?.Matches.Count ?? 0;
            var tiles = Descendants((FrameworkElement)card.FindName("Last5"))
                .OfType<ItemsControl>()
                .SelectMany(Descendants)
                .OfType<TextBlock>()
                .Count(t => t.ActualWidth > 0);
            if (tiles != shown)
                problems.Add($"{who}: {tiles} of {shown} matches show");
            var figures = Descendants((FrameworkElement)card.FindName("Figures"))
                .OfType<TextBlock>()
                .Where(t => t.ActualWidth > 0 && NaturalWidth(t) > t.ActualWidth + 1)
                .Select(t => t.Text);
            problems.AddRange(figures.Select(f => $"{who}: \"{f}\" is cut off"));

            // Big enough on screen to read: the name, drawn at 21 units, shows at 12px or more.
            var nameSize = On(view, card).Height / card.ActualHeight * 21;
            if (nameSize < 12)
                problems.Add($"{who}: names show at only {nameSize:0.#}px");
        }
        Program.Check(
            $"{name}: every card's parts fit inside it, in order, and stay readable",
            problems.Count == 0,
            string.Join("; ", problems.Take(4)) + (problems.Count > 4 ? $"; and {problems.Count - 4} more" : "")
        );

        var boardBox = (FrameworkElement)view.FindName("Board");
        var box = boardBox is null ? Rect.Empty : On(view, boardBox);
        Program.Check(
            $"{name}: the party fits the window",
            boardBox is not null && box.Left >= 0 && box.Top >= 0 && box.Right <= view.ActualWidth + Slack && box.Bottom <= view.ActualHeight + Slack,
            boardBox is null ? "not found" : $"{box.Width:0}x{box.Height:0}px in {view.ActualWidth:0}x{view.ActualHeight:0}"
        );
        if (boardBox is Viewbox { Child: FrameworkElement page } && page.ActualWidth > 0 && view.ActualWidth >= 1280)
        {
            var scale = box.Width / page.ActualWidth;
            var least = view.ActualHeight < 800 ? 0.85 : 0.97;
            Program.Check($"{name}: the text isn't shrunk to fit", scale >= least, $"shown at {scale:P0}");
        }
    }

    private static Uri SampleCardArt(int i)
    {
        if (Environment.GetEnvironmentVariable("WAWP_CHECKS_CARDS") is { Length: > 0 } folder
            && Path.Combine(folder, $"{i + 1}.png") is var card
            && File.Exists(card))
            return new Uri(card);
        return Environment.GetEnvironmentVariable("WAWP_CHECKS_MAP") is { Length: > 0 } map && File.Exists(map)
            ? new Uri(map)
            : null;
    }

    // The settings: one column of groups that fits the window's width.
    private static void RenderSettings(string output, string name, int width, int height)
    {
        var view = new Views.Settings();
        var host = LaidOut(view, width, height);
        Program.Check($"{name}: sign-in and minimized launch have separate switches",
            view.FindName("StartWithWindows") is CheckBox { ActualWidth: > 0 }
            && view.FindName("StartMinimized") is CheckBox minimized
            && minimized.ActualWidth > 0 && minimized.IsChecked == WAWP.Properties.Settings.Default.StartMinimized);
        var page = (FrameworkElement)view.FindName("Page");
        var bounds = page is null
            ? Rect.Empty
            : page.TransformToAncestor(view).TransformBounds(new Rect(0, 0, page.ActualWidth, page.ActualHeight));
        Program.Check(
            $"{name}: the settings fit the window's width",
            page is { ActualWidth: > 0 } && bounds.Left >= 0 && bounds.Right <= width + Slack,
            page is null ? "not found" : $"{bounds.Left:0} to {bounds.Right:0}"
        );
        var cut = Descendants(view)
            .OfType<TextBlock>()
            .Where(t => t.ActualWidth > 0 && t.TextWrapping == TextWrapping.NoWrap && NaturalWidth(t) > t.ActualWidth + 1)
            .Select(t => t.Text)
            .ToList();
        Program.Check($"{name}: no setting's name is cut off", cut.Count == 0, string.Join("; ", cut.Take(3)));
        Save(output, name, host, width, height);
    }

    // The styles and fonts the views use, from WAWP's App.xaml in the repository.
    private static void LoadAppResources(Application app)
    {
        var path =
            FindAppXaml()
            ?? throw new FileNotFoundException("WAWP/App.xaml not found above " + AppContext.BaseDirectory);
        var xaml = File.ReadAllText(path);
        const string open = "<Application.Resources>";
        var start = xaml.IndexOf(open, StringComparison.Ordinal) + open.Length;
        var end = xaml.IndexOf("</Application.Resources>", StringComparison.Ordinal);
        var context = new ParserContext { BaseUri = new Uri("pack://application:,,,/WAWP;component/") };
        app.Resources = (ResourceDictionary)XamlReader.Parse(
            "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
                + "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" "
                + "xmlns:c=\"clr-namespace:WAWP.Controls;assembly=WAWP\">"
                + xaml[start..end]
                + "</ResourceDictionary>",
            context
        );
    }

    private static string FindAppXaml()
    {
        foreach (var from in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var dir = new DirectoryInfo(from); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "WAWP", "App.xaml");
                if (File.Exists(candidate))
                    return candidate;
            }
        return null;
    }

    private static void Render(
        string output,
        string name,
        int width,
        int height,
        Variant variant,
        string side = "Defending",
        string queue = "swiftplay",
        string mode = "Swiftplay",
        Action<MatchViewModel> tweak = null
    )
    {
        var model = SampleMatch(variant, side, queue, mode);
        tweak?.Invoke(model);
        var view = new Views.Match { DataContext = model };
        var host = LaidOut(view, width, height);
        if (variant == Variant.AgentSelect)
            CheckPicks(name, view, side, queue);
        else
            CheckRows(name, view, 10);
        CheckMatch(name, view, variant);
        var scores = Descendants(view).OfType<FrameworkElement>()
            .Where(row => row.ActualHeight > 0 && (variant == Variant.AgentSelect ? row is PickRow : row is PlayerControl))
            .SelectMany(row => Descendants(row).OfType<ScoreBadge>()).ToList();
        Program.Check($"{name}: score badges fit beside each player",
            scores.Count == (variant == Variant.AgentSelect ? 5 : 10) &&
            scores.All(b => b.ActualWidth > 0 && On(view, b).Right <= view.ActualWidth + Slack),
            $"{scores.Count} badges");
        var aligned = scores.Count > 0;
        foreach (var team in scores.GroupBy(b => On(view, b).Left > view.ActualWidth / 2))
        {
            var crowns = team.Select(b => (FrameworkElement)b.FindName("Crown")).Where(c => c.Visibility == Visibility.Visible).Select(c => On(view, c)).ToList();
            var points = team.Select(b => On(view, (FrameworkElement)b.FindName("Points"))).ToList();
            aligned &= crowns.Count > 0 && crowns.All(c => Math.Abs(c.Left - crowns[0].Left) < 1 && Math.Abs(c.Width - crowns[0].Width) < 1)
                && points.All(p => Math.Abs(p.Left - points[0].Left) < 1 && p.Left > crowns[0].Right);
        }
        Program.Check($"{name}: crowns and numbers stay aligned across grades and partial scores", aligned);
        var icons = Descendants(view).OfType<Crest>().Where(c => c.ActualWidth > 0 && Shown(c, view)).SelectMany(Descendants).OfType<Icon>().ToList();
        Program.Check($"{name}: the badges' icons show whole", icons.Count >= 4 && icons.All(i => i.ActualWidth >= 14 && i.FitsItsSpace),
            $"{icons.Count} icons");
        CheckTagFollowsLink(name, view);
        Save(output, name, host, width, height);
    }

    private static Grid LaidOut(FrameworkElement view, int width, int height)
    {
        // As MainWindow shows a page: over the backdrop.
        var host = new Grid { Background = Brush(Background), Width = width, Height = height };
        host.Children.Add(new Backdrop());
        host.Children.Add(view);
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        view.Opacity = 1; // the view fades in when shown, which doesn't happen off screen
        host.UpdateLayout();
        return host;
    }

    private static void Save(string output, string name, Grid host, int width, int height)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, name + ".png"));
        encoder.Save(file);
    }

    private static void CheckPartyMarks(string name, IEnumerable<(Player Player, FrameworkElement Row)> rows)
    {
        var wrong = new List<string>();
        foreach (var (player, row) in rows)
        {
            var colour = (Color)ColorConverter.ConvertFromString(player.PlayerUiData.PartyColour);
            if (row.FindName("Party") != null
                || row.FindName("PartyStripe") is not Border { ActualWidth: >= 8, Background: SolidColorBrush stripe } || stripe.Color != colour
                || row.FindName("PartyFill") is not Plate { ActualWidth: >= 90, Background: SolidColorBrush fill } || fill.Color != colour)
                wrong.Add(player.IgnData?.PlainName);
        }
        Program.Check($"{name}: parties show as a block behind the portrait and a stripe in their colour, without labels",
            wrong.Count == 0, string.Join("; ", wrong.Take(3)));
    }

    private static double Middle(Rect r) => (r.Left + r.Right) / 2;

    // Where an element is on screen, in the view's pixels.
    private static Rect On(FrameworkElement view, FrameworkElement e) =>
        e.TransformToAncestor(view).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    // The face-off's rows: every player shows, each row's parts sit inside it without touching
    // one another, nothing in it is cut off, rows are big enough to read, the other team's rows
    // mirror yours with their text still reading left to right, and it all fits the window.
    private static void CheckRows(string name, FrameworkElement view, int expected)
    {
        var rows = Descendants(view).OfType<PlayerControl>().ToList();
        Program.Check(
            $"{name}: all {expected} players show",
            rows.Count == expected && rows.All(c => c.ActualHeight > 0),
            $"{rows.Count} found"
        );

        CheckPartyMarks(name, rows.Where(r => r.ActualHeight > 0).Select(r => (r.PlayerCell, (FrameworkElement)r)));

        string[] order = { "Portrait", "NameBlock", "Last5", "Rank", "Peak", "WawpRating", "Figures" };
        var problems = new List<string>();
        foreach (var row in rows)
        {
            var who = row.PlayerCell?.IgnData?.PlainName ?? "?";
            var parts = order.Select(part => row.FindName(part) as FrameworkElement).ToList();
            if (parts.Any(p => p is null))
            {
                problems.Add($"{who}: a part of the row is missing");
                continue;
            }
            Rect In(FrameworkElement e) =>
                e.TransformToAncestor(row).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

            for (var i = 0; i < parts.Count; i++)
            {
                // A player with no peak rank has nothing in that column.
                if (order[i] == "Peak" && row.PlayerCell.RankData?.PeakImage is null)
                    continue;
                var b = In(parts[i]);
                if (b.Width < 1 || b.Height < 1)
                    problems.Add($"{who}: {order[i]} doesn't show");
                if (b.Left < -Slack || b.Right > row.ActualWidth + Slack || b.Top < -Slack || b.Bottom > row.ActualHeight + Slack)
                    problems.Add($"{who}: {order[i]} runs off the row");
                for (var j = i + 1; j < parts.Count; j++)
                    if (Rect.Intersect(b, In(parts[j])) is { IsEmpty: false, Width: > Slack, Height: > Slack })
                        problems.Add($"{who}: {order[i]} runs into {order[j]}");
            }

            // The name with its badges, and the last 5 matches, fit their columns.
            var nameBlock = (Panel)parts[1];
            var nameLine = (FrameworkElement)nameBlock.Children[0];
            if (nameLine.ActualWidth > nameBlock.ActualWidth + Slack)
                problems.Add($"{who}: name and badges are cut off");
            var matches = Descendants(parts[2]).OfType<ItemsControl>().First();
            if (matches.ActualWidth > parts[2].ActualWidth + Slack)
                problems.Add($"{who}: last 5 matches are cut off");
            var shown = row.PlayerCell.RecentStats?.Matches.Count ?? 0;
            var tiles = Descendants(matches).OfType<TextBlock>().Count(t => t.ActualWidth > 0);
            var portraits = Descendants(matches).OfType<Image>().Where(i => i.Source != null && i.ActualHeight > 0).ToList();
            if (portraits.Count != shown || portraits.Any(i => i.Parent is not Grid tile ||
                !tile.Children.OfType<TextBlock>().Any(label => On(view, i).Bottom <= On(view, label).Top + Slack
                    && Math.Abs(On(view, i).Left + On(view, i).Width / 2 - On(view, label).Left - On(view, label).Width / 2) <= Slack)))
                problems.Add($"{who}: recent agent icons missing or misaligned");
            if (tiles != shown)
                problems.Add($"{who}: {tiles} of {shown} matches show");

            // Big enough on screen to read: the name, drawn at 19 units, shows at 12px or more, and the
            // smallest words, drawn at 12, at 9 or more.
            var onScreen = On(view, row);
            var nameSize = onScreen.Height / row.ActualHeight * 19;
            if (nameSize < 12)
                problems.Add($"{who}: names show at only {nameSize:0.#}px");

            // Every figure has its name right under it, and neither is cut off.
            var figures = ((Panel)parts[6]).Children.OfType<StackPanel>().Select(s => s.Children.OfType<TextBlock>().ToList()).ToList();
            if (!figures.Select(f => f[1].Text).SequenceEqual(new[] { "K/D", "HS", "ACS", "Act WR" })
                || figures.Any(f => f.Any(t => t.ActualWidth < 1 || NaturalWidth(t) > t.ActualWidth + 1)
                    || Math.Abs(Middle(In(f[0])) - Middle(In(f[1]))) > 1.5))
                problems.Add($"{who}: figures or their names are cut off or out of line");
            var backwards = Descendants(row).OfType<TextBlock>().FirstOrDefault(t => t.FlowDirection != FlowDirection.LeftToRight);
            if (backwards != null)
                problems.Add($"{who}: \"{backwards.Text}\" isn't laid out left to right");
        }
        Program.Check(
            $"{name}: every row's parts fit inside it, apart from each other, and stay readable",
            problems.Count == 0,
            string.Join("; ", problems.Take(4)) + (problems.Count > 4 ? $"; and {problems.Count - 4} more" : "")
        );

        // The two teams face each other: portraits at the page's outer edges, on both sides.
        var boards = Descendants(view).OfType<TeamBoard>().Where(b => b.ActualHeight > 0).ToList();
        Program.Check(
            $"{name}: the teams mirror each other, with portraits at the outer edges",
            boards.Count == 2
                && boards.All(b => Descendants(b).OfType<PlayerControl>().All(r =>
                {
                    var (row, face) = (On(view, r), On(view, (FrameworkElement)r.FindName("Portrait")));
                    return b.Mirrored ? Math.Abs(row.Right - face.Right) < 1.5 : Math.Abs(row.Left - face.Left) < 1.5;
                }))
                && boards.Count(b => b.Mirrored) == 1
        );

        var boardBox = (FrameworkElement)view.FindName("Board");
        var box = boardBox is null ? Rect.Empty : On(view, boardBox);
        Program.Check($"{name}: full scoreboard visible without scrolling", box.Bottom <= view.ActualHeight + Slack
            && rows.All(r => On(view, r).Bottom <= view.ActualHeight + Slack));
        Program.Check(
            $"{name}: the teams fit the window's width",
            boardBox is not null && box.Left >= 0 && box.Top >= 0 && box.Right <= view.ActualWidth + Slack,
            boardBox is null ? "not found" : $"{box.Width:0}x{box.Height:0}px in {view.ActualWidth:0}x{view.ActualHeight:0}"
        );

        // The page fills the window, rather than ending partway down it: no more than a little is
        // left empty below, or in a very wide one beside it.
        Program.Check($"{name}: the page fills the window",
            box.Height >= (view.ActualHeight - 24) * 0.97 || box.Width >= (view.ActualWidth - 28) * 0.99 && box.Height >= (view.ActualHeight - 24) * 0.9,
            $"{box.Width:0}x{box.Height:0}px in {view.ActualWidth:0}x{view.ActualHeight:0}");

        // In an ordinary window the page isn't shrunk: it's laid out as wide as the window (see
        // WAWP/Helpers/BoardFit.cs), so the text shows at its real size, and scrolls if it's tall.
        if (boardBox is Viewbox { Child: FrameworkElement page } && page.ActualWidth > 0 && view.ActualWidth >= 1280)
        {
            var scale = box.Width / page.ActualWidth;
            // A tall page scrolls, and its scroll bar can take a little off the narrowest page.
            const double least = 0.95;
            Program.Check($"{name}: the text isn't shrunk to fit", scale >= least, $"shown at {scale:P0}");
        }
    }

    // The match view: your team first with the other below, each with its average rank; the
    // line explaining the badges; and the banner.
    // Agent select, laid out as the game lays it out: your five teammates as wide rows down the
    // left, each with the agent they've picked (or that they're still choosing), their name, rank,
    // figures and last 5 side by side and nothing cut off; the side you start on large on the
    // right, in its colour, beside the rows; everything inside the window.
    private static void CheckPicks(string name, FrameworkElement view, string side, string queue)
    {
        var rows = Descendants(view).OfType<PickRow>().Where(r => r.ActualHeight > 0).ToList();
        Program.Check($"{name}: all 5 of your team show in agent select", rows.Count == 5, $"{rows.Count} found");
        CheckPartyMarks(name, rows.Select(r => (r.Player, (FrameworkElement)r)));
        if (rows.Count == 0)
            return;

        string[] order = { "Agent", "NameBlock", "Rank", "WawpRating", "Figures", "Last5" };
        var problems = new List<string>();
        foreach (var row in rows)
        {
            var r = On(view, row);
            var parts = order.Select(p => (p, e: row.FindName(p) as FrameworkElement)).ToList();
            foreach (var (p, e) in parts)
                if (e is null || e.ActualWidth < 1)
                    problems.Add($"{p} missing");
                else if (!r.Contains(On(view, e)) && !Inside(r, On(view, e)))
                    problems.Add($"{p} outside its row");
            for (var i = 1; i < parts.Count; i++)
                if (parts[i - 1].e is { ActualWidth: > 0 } a && parts[i].e is { ActualWidth: > 0 } b
                    && On(view, a).Right > On(view, b).Left + Slack)
                    problems.Add($"{parts[i - 1].p} runs into {parts[i].p}");
            var cut = Descendants(row)
                .OfType<TextBlock>()
                .Where(t => t.ActualWidth > 0 && t.TextTrimming == TextTrimming.None && NaturalWidth(t) > t.ActualWidth + 1)
                .Select(t => t.Text);
            problems.AddRange(cut.Select(t => $"\"{t}\" cut off"));
        }
        Program.Check($"{name}: each pick row's parts sit side by side, nothing cut off", problems.Count == 0, string.Join("; ", problems.Distinct()));

        var heights = rows.Select(r => On(view, r).Height).ToList();
        Program.Check(
            $"{name}: pick rows are tall enough to read and fit the window",
            heights.Min() >= 48 && rows.All(r => On(view, r).Bottom <= view.ActualHeight + Slack),
            $"{heights.Min():0}px tall"
        );

        Program.Check($"{name}: live countdown visible", view.FindName("PickClock") is TextBlock { Text: "1:12", ActualHeight: > 0 });
        string Pick(PickRow row) => (row.FindName("PickText") as TextBlock)?.Text;
        Program.Check(
            $"{name}: each row says the agent picked and whether it's locked in",
            Pick(rows[0]) == $"{SampleFiles.AgentNames[0]} · Locked in"
                && Pick(rows[2]) == $"{SampleFiles.AgentNames[2]} · Picking"
                && Pick(rows[3]) == "Choosing an agent…",
            string.Join(" | ", rows.Select(Pick))
        );

        var panel = view.FindName("SidePanel") as FrameworkElement;
        var big = view.FindName("SideBig") as TextBlock;
        if (panel is not { ActualWidth: > 0 } || big is not { ActualWidth: > 0 })
        {
            Program.Check($"{name}: your starting side shows large", false, "not found");
            return;
        }
        var place = On(view, panel);
        var words = On(view, big);
        var colour = ((view.FindName("SideFill") as System.Windows.Shapes.Path)?.Fill as SolidColorBrush)?.Color;
        var expected = side switch
        {
            "Attacking" => ((SolidColorBrush)Application.Current.Resources["Danger"]).Color,
            "Defending" => ((SolidColorBrush)Application.Current.Resources["Accent"]).Color,
            _ => (Color)ColorConverter.ConvertFromString(StartInfo.For(side, queue, "").Colour)
        };
        var headline = side switch
        {
            "Attacking" => "ATTACKING",
            "Defending" => "DEFENDING",
            _ => queue == "deathmatch" ? "FREE FOR ALL" : "NO SIDES"
        };
        Program.Check(
            $"{name}: your starting side shows large, in its colour, beside your team",
            big.Text == headline
                && words.Height >= 28
                && colour == expected
                && place.Left >= rows.Max(r => On(view, r).Right) - Slack
                && place.Right <= view.ActualWidth + Slack
                && place.Bottom <= view.ActualHeight + Slack
                && Inside(place, words)
                && big.Foreground is SolidColorBrush { Color: { R: < 30, G: < 30, B: < 40 } }
                && view.FindName("SideMark") is SideEmblem { ActualHeight: >= 100 } mark && mark.Kind == ((MatchViewModel)view.DataContext).Start.Kind
                && On(view, mark).Bottom <= On(view, big).Top && On(view, mark).Top >= On(view, (FrameworkElement)view.FindName("ClockPlate")).Bottom - Slack
                && NaturalWidth(big) <= big.ActualWidth + 1,
            $"\"{big.Text}\" {words.Height:0}px tall"
        );

        // No rounds or halves: just the side. Modes without sides say why there are none.
        var note = view.FindName("SideNote") as TextBlock;
        Program.Check(
            $"{name}: no halves or rounds shown",
            view.FindName("Halves") is null
                && !Descendants(panel).OfType<TextBlock>().Any(t => t.Text.Contains("Round", StringComparison.Ordinal))
        );
        if (side is "Attacking" or "Defending")
            Program.Check($"{name}: no note in a mode with sides", note is { ActualWidth: < 1 });
        else
            Program.Check(
                $"{name}: a line says the mode has no sides",
                note is { ActualWidth: > 0 } && Inside(place, On(view, note)),
                note?.Text
            );

        // Where the enemy team will be, unless it's every player for themselves.
        var enemy = view.FindName("EnemyWait") as FrameworkElement;
        Program.Check(
            queue == "deathmatch"
                ? $"{name}: no enemy team card when it's every player for themselves"
                : $"{name}: the enemy team card says it shows when the match loads",
            queue == "deathmatch" ? enemy is { ActualHeight: < 1 } : enemy is { ActualHeight: > 0 } && Inside(place, On(view, enemy))
        );
    }

    // Whether an element and everything it sits in up to the view are visible: a hidden table's
    // rows keep their old size.
    private static bool Shown(FrameworkElement e, FrameworkElement view)
    {
        for (DependencyObject at = e; at is not null && at != view; at = VisualTreeHelper.GetParent(at))
            if (at is UIElement { Visibility: not Visibility.Visible })
                return false;
        return true;
    }

    private static bool Inside(Rect outer, Rect inner) =>
        inner.Left >= outer.Left - Slack && inner.Right <= outer.Right + Slack
        && inner.Top >= outer.Top - Slack && inner.Bottom <= outer.Bottom + Slack;

    private static void CheckMatch(string name, FrameworkElement view, Variant variant)
    {
        var left = (TeamBoard)view.FindName("LeftBoard");
        var right = (TeamBoard)view.FindName("RightBoard");
        var score = (FrameworkElement)view.FindName("MatchScore");
        if (variant == Variant.InMatch)
        {
            Program.Check($"{name}: the score shows large in the middle of the banner, with its total",
                view.FindName("OurRounds") is TextBlock { Text: "8", ActualWidth: > 0, FontSize: >= 40 }
                && view.FindName("TheirRounds") is TextBlock { Text: "5", ActualWidth: > 0, FontSize: >= 40 }
                && Math.Abs(Middle(On(view, score)) - view.ActualWidth / 2) < 2
                && view.FindName("TotalRounds") is TextBlock { Text: "13 rounds", ActualWidth: > 0 }
                && score.ActualWidth > 0);
        }
        else Program.Check($"{name}: no invented score", score.Visibility == Visibility.Collapsed);
        bool Shows(TeamBoard board, string title) =>
            board is { ActualHeight: > 0 }
            && board.Title == title
            && board.FindName("TitleText") is TextBlock { ActualWidth: > 0 }
            && board.FindName("AverageRank") is FrameworkElement { ActualWidth: > 0 } average
            && On(view, average).Height >= 12;
        if (variant == Variant.AgentSelect)
            Program.Check(
                $"{name}: no team tables in agent select, which has its own layout",
                left is { ActualHeight: < 1 } && right is { ActualHeight: < 1 }
            );
        else
            Program.Check($"{name}: your team shows first, with its average rank", Shows(left, "Your team"));
        if (variant != Variant.AgentSelect)
            Program.Check(
                $"{name}: the enemy team faces yours, with its average rank",
                Shows(right, "Enemy team") && On(view, right).Left >= On(view, left).Right - Slack
                    && Math.Abs(On(view, right).Top - On(view, left).Top) <= Slack
            );

        // The line explaining the badges sits under the tables and lists only this match's badges.
        var legend = (FrameworkElement)view.FindName("BadgeLegend");
        if (legend is null || legend.ActualWidth < 1)
            Program.Check($"{name}: the line explaining the badges shows", false, "not found");
        else
        {
            var l = On(view, legend);
            var lowest = Descendants(view)
                .OfType<FrameworkElement>()
                .Where(c => c is PlayerControl or PickRow && Shown(c, view) && c.ActualHeight > 0)
                .Max(c => On(view, c).Bottom);
            Program.Check(
                $"{name}: the line explaining the badges shows under the players, readable",
                l.Top >= lowest - Slack && l.Height >= 11,
                $"{l.Height:0}px tall, top {l.Top:0} vs players' bottom {lowest:0}, view {view.ActualHeight:0}"
            );
            var labels = Descendants(legend).OfType<TextBlock>().Where(t => t.ActualWidth > 0).Select(t => t.Text).ToList();
            var expected = new[] { "On your team before", "Against you before", "Possible smurf", "Hover a badge for details" }
                .Where(text => variant != Variant.AgentSelect || text != "Against you before");
            Program.Check(
                $"{name}: the line lists only this match's badges",
                labels.SequenceEqual(expected),
                string.Join(", ", labels)
            );
        }

        // Banner: the map's name, and under it a badge each for the mode, server, ping and side, in
        // a line, shrinking to fit rather than running into the score or the buttons.
        var info = (Viewbox)view.FindName("MatchInfo");
        var actions = (FrameworkElement)view.FindName("Actions");
        var described = info?.Child as FrameworkElement;
        if (described is null || actions is null)
            Program.Check($"{name}: the mode and server fit in the banner", false, "not found");
        else
        {
            var d = On(view, described);
            // How much the description is shrunk, apart from the page's own scaling.
            var banner = (FrameworkElement)view.FindName("Banner");
            var page = banner is { ActualHeight: > 0 } ? On(view, banner).Height / banner.ActualHeight : 1;
            var scale = described.ActualHeight > 0 ? d.Height / described.ActualHeight / page : 0;
            var badges = new[] { "ModeChip", "ServerChip", "PingChip", "Side" }
                .Select(p => view.FindName(p) as Plate)
                .Where(e => e is { ActualWidth: > 0 })
                .ToList();
            var at = badges.Select(e => On(view, e)).ToList();
            var map = On(view, (FrameworkElement)view.FindName("MapName"));
            var inLine = badges.Count >= 3
                && at.Zip(at.Skip(1)).All(pair => pair.First.Right < pair.Second.Left && Math.Abs(pair.First.Top - pair.Second.Top) <= Slack)
                && at.All(r => r.Top >= map.Bottom - 4 * page);
            var limit = score.ActualWidth > 0 ? score : actions;
            Program.Check(
                $"{name}: the map, mode, server and ping sit in the banner, clear of the score and the buttons",
                d.Width > 0 && d.Left >= 0 && d.Right <= On(view, limit).Left + Slack && scale >= 0.7 && inLine
                    && (score.ActualWidth < 1 || On(view, score).Right <= On(view, actions).Left + Slack),
                $"shown at {scale:P0}, {badges.Count} badges"
            );
            Program.Check(
                $"{name}: the mode, server and ping each stand out as a badge in their own colour",
                badges.Count >= 3 && badges.All(c => c.Background is SolidColorBrush { Color.A: 255 })
                    && badges.Select(c => ((SolidColorBrush)c.Background).Color).Distinct().Count() == badges.Count
            );
            var expectedMode = variant switch
            {
                Variant.AgentSelect => ((MatchViewModel)view.DataContext).Match.GameMode,
                Variant.LongModeName => "Team Deathmatch",
                _ => "Competitive"
            };
            bool Says(string element, string text) =>
                view.FindName(element) is TextBlock { ActualWidth: > 0 } block && block.Text == text;
            Program.Check(
                $"{name}: the banner names the map, mode and server",
                Says("MapName", ((MatchViewModel)view.DataContext).Match.Map) && Says("ModeName", expectedMode) && Says("ServerName", "Frankfurt") && Says("PingText", "24 ms")
            );
        }

        var side = (FrameworkElement)view.FindName("Side");
        if (variant == Variant.AgentSelect)
            Program.Check(
                $"{name}: your starting side shows in the banner too",
                ((MatchViewModel)view.DataContext).Match.Side is ""
                    ? side is { ActualWidth: < 1 }
                    : side is { ActualWidth: > 0 } && view.FindName("SideName") is TextBlock { Text: "Defending" or "Attacking" }
            );
        else
            Program.Check($"{name}: no starting side once the match is on", side is { ActualWidth: < 1 });

        var notice = (TextBlock)view.FindName("RateLimitText");
        if (variant == Variant.InMatch)
            Program.Check(
                $"{name}: the rate limit notice shows in the banner",
                notice is { ActualWidth: > 0 }
                    && notice.Text.StartsWith("Riot ", StringComparison.Ordinal)
                    && On(view, notice).Right <= view.ActualWidth
                    && NaturalWidth(notice) <= notice.ActualWidth + Slack
            );
        else
            Program.Check($"{name}: no rate limit notice when Riot isn't limiting", notice is { ActualWidth: < 1 });
        Program.Check(
            $"{name}: the refresh button says whether it's live or in game",
            view.FindName("Countdown") is TextBlock { ActualWidth: > 0, Text: "Live" or "In game" } countdown
                && NaturalWidth(countdown) <= countdown.ActualWidth + Slack
        );
    }

    private static MatchViewModel SampleMatch(
        Variant variant,
        string side = "Defending",
        string queue = "swiftplay",
        string mode = "Swiftplay",
        bool loaded = false
    )
    {
        var title = variant switch
        {
            Variant.AgentSelect => "LAST 5 SWIFTPLAY",
            Variant.LongModeName => "LAST 5 TEAM DEATHMATCH",
            _ => "LAST 5 RANKED"
        };
        var players = SamplePlayers(title, showRr: variant == Variant.InMatch, loaded: loaded);

        var left = players.Take(5).ToList();
        var right = variant == Variant.AgentSelect ? new List<Player>() : players.Skip(5).ToList();
        if (variant == Variant.AgentSelect)
        {
            // Three locked in, one hovering an agent and one yet to pick.
            var root = Constants.LocalAppDataPath;
            for (var i = 0; i < left.Count; i++)
                left[i].Pick = i == 3
                    ? null
                    : new AgentPick(new Uri(SampleFiles.AgentImagePath(root, i)), SampleFiles.AgentNames[i], i != 2);
        }
        return new MatchViewModel
        {
            PickTime = "1:12",
            IsAgentSelect = variant == Variant.AgentSelect,
            Start = variant == Variant.AgentSelect ? StartInfo.For(side, queue, mode) : null,
            LeftTitle = variant == Variant.AgentSelect && queue == "deathmatch" ? "Players" : "Your team",
            LeftPlayerList = left,
            RightPlayerList = right,
            LeftAverage = PlayerHints.AverageRank(left.Select(p => p.RankData.Tiers[0])),
            RightAverage = PlayerHints.AverageRank(right.Select(p => p.RankData.Tiers[0])),
            BadgeLegend = PlayerHints.Legend(left.Concat(right)),
            Match = new MatchDetails
            {
                Score = variant == Variant.InMatch ? new MatchScore(8, 5) : null,
                GameMode = variant switch
                {
                    Variant.AgentSelect => mode,
                    Variant.LongModeName => "Team Deathmatch",
                    _ => "Competitive"
                },
                Map = "Haven",
                // A drawn stand-in; name a real map picture in WAWP_CHECKS_MAP to see it in the renders.
                MapImage = new Uri(
                    Environment.GetEnvironmentVariable("WAWP_CHECKS_MAP") is { Length: > 0 } real && File.Exists(real)
                        ? real
                        : Path.Combine(Constants.LocalAppDataPath, "map.png")
                ),
                // The tall map picture: WAWP_CHECKS_MAP_TALL names a real one; else the wide one.
                MapTallImage = new Uri(
                    Environment.GetEnvironmentVariable("WAWP_CHECKS_MAP_TALL") is { Length: > 0 } tall && File.Exists(tall)
                        ? tall
                        : Environment.GetEnvironmentVariable("WAWP_CHECKS_MAP") is { Length: > 0 } wide && File.Exists(wide)
                            ? wide
                            : Path.Combine(Constants.LocalAppDataPath, "map.png")
                ),
                Server = "Frankfurt",
                Ping = 24,
                ServerPod = "sample",
                Side = variant == Variant.AgentSelect ? side : ""
            },
            // What the refresh button says: agent select is followed live; a match isn't reloaded.
            RefreshTime = variant == Variant.AgentSelect ? "Live" : "In game",
            // The longest notice: one kind of request waits.
            RateLimitNotice = variant == Variant.InMatch && !loaded ? "Riot limit on match history: 42s" : null
        };
    }

    // Ten sample players. Named players link to their tracker, as in WAWP; the 3rd has a name
    // longer than Riot allows and the 5th hides theirs. The 4th and 7th have played you before,
    // the 2nd and 7th are possible smurfs, and the 10th's last 5 are still loading.
    private static List<Player> SamplePlayers(string title, bool showRr, bool loaded = false)
    {
        var root = Constants.LocalAppDataPath;
        var gun = new Uri(Path.Combine(root, "gun.png"));
        int[] tiers = { 14, 19, 0, 16, 22, 12, 21, 17, 9, 27 };
        int[] levels = { 120, 25, 301, 87, 456, 33, 210, 18, 64, 512 };
        string[] parties =
        {
            "#C6F31C", "#C6F31C", "Transparent", "Transparent", "Transparent",
            "#FF7AE0", "#FF7AE0", "#FF7AE0", "Transparent", "Transparent"
        };

        var players = new List<Player>();
        for (var i = 0; i < 10; i++)
        {
            var tier = tiers[i];
            var previous = new[] { tier, Math.Max(0, tier - 1), Math.Max(0, tier - 3), 0 };
            var peak = tier == 0 ? 0 : Math.Min(27, tier + i % 3);
            var rank = new RankData
            {
                RankImages = previous.Select(LiveMatch.RankImage).ToArray(),
                RankNames = previous.Select(LiveMatch.RankName).ToArray(),
                Tiers = previous,
                PeakTier = peak,
                PeakAct = peak > 0 ? "S26 A3" : null,
                PeakImage = peak > 0 ? LiveMatch.RankImage(peak) : null,
                PeakName = peak > 0 ? LiveMatch.RankName(peak) : null,
                ActWins = tier == 0 ? 0 : 10 + i,
                ActGames = tier == 0 ? 0 : 22 + i,
                Rr = 20 + 7 * i
            };

            var matches = Enumerable
                .Range(0, 5)
                .Select(m =>
                {
                    var won = (i + m) % 3 != 0;
                    return new RecentMatch
                    {
                        MatchId = $"sample-{i}-{m}",
                        AgentImage = AgentIcon(root, (i + m * 3) % SampleFiles.Agents),
                        Kda = $"{8 + (i * 7 + m * 5) % 19}/{6 + (i + m * 3) % 13}/{(i * 3 + m) % 11}",
                        ResultColour = won ? "#21E6E6" : "#FF5470",
                        ResultLetter = won ? "W" : "L",
                        Tooltip = "Haven · Win 13-9",
                        AgentName = SampleFiles.AgentNames[(i + m * 3) % SampleFiles.Agents],
                        Map = new[] { "Haven", "Ascent", "Lotus", "Sunset", "Bind" }[m % 5],
                        Result = won ? "Win" : "Loss",
                        Score = won ? "13-9" : "10-13",
                        Acs = (180 + (i * 31 + m * 17) % 140).ToString(),
                        Headshots = $"{14 + (i * 7 + m * 3) % 22}%",
                        When = $"{1 + m * 5}h ago",
                        Rr = showRr ? (won ? "+18" : "-15") : null
                    };
                })
                .ToList();
            var stats =
                i == 9 && !loaded
                    ? RecentStatsData.Loading
                    : new RecentStatsData
                    {
                        Matches = matches,
                        Kd = (1.24 - i * 0.04).ToString("0.00", CultureInfo.InvariantCulture),
                        Acs = (231 - i * 5).ToString(),
                        Headshots = $"{24 + i * 7 % 13}%",
                        Record = "3W 2L",
                        Complete = true
                    };
            stats.Title = title;

            players.Add(
                new Player
                {
                    Active = Visibility.Visible,
                    IdentityData = new IdentityData
                    {
                        Image = new Uri(SampleFiles.AgentImagePath(root, i)),
                        Name = SampleFiles.AgentNames[i],
                        // The lobby's tall card art: card pictures aren't kept on disk, so a folder
                        // of them named in WAWP_CHECKS_CARDS (1.png, 2.png...), or the map, stands in.
                        Art = SampleCardArt(i),
                        Title = i % 3 == 2 ? null : $"Title {i + 1}"
                    },
                    IgnData = SampleName(
                        i switch
                        {
                            2 => "AVeryLongPlayerName#0001",
                            4 => "----",
                            _ => $"Player {i + 1}#TAG"
                        }
                    ),
                    AccountLevel = levels[i].ToString(CultureInfo.InvariantCulture),
                    SeasonScore = i == 9 && !loaded ? null : new WawpScore(new RoundTotals(100, 59 - i * 2, 84 - i * 3,
                        30000 - i * 1800, 5400 - i * 1100), 5, i == 2 && !loaded ? 12 : 5),
                    PlayerUiData = new PlayerUIData
                    {
                        IsYou = i == 0,
                        PartyColour = parties[i],
                        PartyLabel = parties[i] == "Transparent" ? null : LiveMatch.PartyLabel(parties.Count(c => c == parties[i])),
                        Puuid = Guid.NewGuid()
                    },
                    RankData = rank,
                    MatchHistoryData = new MatchHistoryData(),
                    SkinData = new SkinData
                    {
                        VandalImage = new Uri(Path.Combine(root, "vandal.png")),
                        PhantomImage = new Uri(Path.Combine(root, "phantom.png")),
                        VandalName = "Prime Vandal",
                        PhantomName = "Glitchpop Phantom"
                    },
                    TeamId = i < 5 ? "Blue" : "Red",
                    RecentStats = stats,
                    PlayedBefore = i switch
                    {
                        3 => new PlayedBeforeInfo($"On your team in your last match ({SampleFiles.AgentNames[3]} 9/12/4) · you lost", PlayedBeforeSide.WithYou),
                        6 => new PlayedBeforeInfo($"Played against you 2 matches ago ({SampleFiles.AgentNames[6]} 14/3/1) · you won", PlayedBeforeSide.AgainstYou),
                        _ => null
                    },
                    SmurfHint = i is 1 or 6
                        ? "Possible smurf: level 25, Diamond 2, K/D 1.80 in their last 5"
                        : null
                }
            );
        }
        return players;
    }

    // A name as WAWP shows it: linked to the player's tracker, unless it's hidden.
    private static IgnData SampleName(string name)
    {
        var tracker = name == "----" ? null : LiveMatch.TrackerProfile(name);
        return new IgnData
        {
            Username = tracker is null ? name : name + " 🔗",
            TrackerUri = tracker,
            TrackerEnabled = tracker is null ? Visibility.Collapsed : Visibility.Visible,
            TrackerDisabled = tracker is null ? Visibility.Visible : Visibility.Collapsed
        };
    }

    private static ImageSource AgentIcon(string root, int i)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(SampleFiles.AgentImagePath(root, i));
        image.DecodePixelWidth = 96;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static double NaturalWidth(TextBlock text) =>
        new FormattedText(
            text.Text ?? "",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize,
            Brushes.Black,
            VisualTreeHelper.GetDpi(text).PixelsPerDip
        ).WidthIncludingTrailingWhitespace;

    private static Brush Brush(string colour) => (Brush)new BrushConverter().ConvertFromString(colour);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
}
