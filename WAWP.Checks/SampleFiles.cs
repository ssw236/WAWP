using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WAWP.Checks;

// Stand-ins for the files WAWP downloads from valorant-api.com (rank names, rank and agent
// pictures, a map picture), so the checks run anywhere: plain shapes in the right sizes and colours.
public static class SampleFiles
{
    public const int Agents = 10;

    // Returns the folder to use as WAWP's app data folder.
    public static string Create()
    {
        var root = Path.Combine(Path.GetTempPath(), "nowt-checks");
        var valApi = Path.Combine(root, "ValAPI");
        Directory.CreateDirectory(Path.Combine(valApi, "ranksimg"));
        Directory.CreateDirectory(Path.Combine(valApi, "agentsimg"));

        var names = new Dictionary<int, string> { [0] = "UNRANKED", [1] = "Unused1", [2] = "Unused2" };
        string[] groups = { "IRON", "BRONZE", "SILVER", "GOLD", "PLATINUM", "DIAMOND", "ASCENDANT", "IMMORTAL" };
        for (var i = 0; i < groups.Length; i++)
            for (var level = 1; level <= 3; level++)
                names[3 + i * 3 + level - 1] = $"{groups[i]} {level}";
        names[27] = "RADIANT";
        File.WriteAllText(Path.Combine(valApi, "competitivetiers.json"), JsonSerializer.Serialize(names));

        string[] colours = { "#5A5A5A", "#8C6B4F", "#A8B4B8", "#E6C15A", "#3FB2B5", "#C97BE8", "#2FAE6B", "#C94A5E", "#F7E9A0" };
        foreach (var tier in names.Keys)
        {
            var colour = tier < 3 ? "#7F7F7F" : colours[Math.Min((tier - 3) / 3 + 1, colours.Length - 1)];
            Save(Diamond(colour), Path.Combine(valApi, "ranksimg", $"{tier}.png"));
        }

        for (var i = 0; i < Agents; i++)
            Save(Portrait(i), AgentImagePath(root, i));

        Save(RoundedBar(), Path.Combine(root, "gun.png"));
        Save(MapStrip(), Path.Combine(root, "map.png"));
        UseRealPictures(valApi);
        return root;
    }

    // The sample players' agents, as their second line names them.
    public static readonly string[] AgentNames = new string[Agents];

    // The agents the screenshots show, when the real pictures are there.
    private static readonly string[] RealAgents =
        { "Jett", "Sova", "Omen", "Killjoy", "Sage", "Raze", "Reyna", "Fade", "Viper", "Breach" };

    // For screenshots: swaps the drawn stand-ins for the real rank icons and agent pictures from
    // game data WAWP has downloaded, when WAWP_CHECKS_GAME_DATA names its ValAPI folder (on this
    // PC, %LOCALAPPDATA%\WAWP\ValAPI). Without it, as on GitHub, the stand-ins stay.
    private static void UseRealPictures(string valApi)
    {
        for (var i = 0; i < Agents; i++)
            AgentNames[i] = $"Agent {i + 1}";
        // A Vandal and a Phantom skin: WAWP loads those from the web as it runs, so a folder with
        // a vandal.png and a phantom.png, named by WAWP_CHECKS_SKINS, stands in for them.
        var skins = Environment.GetEnvironmentVariable("WAWP_CHECKS_SKINS");
        foreach (var gun in new[] { "vandal.png", "phantom.png" })
        {
            var into = Path.Combine(Path.GetDirectoryName(valApi)!, gun);
            if (!string.IsNullOrEmpty(skins) && File.Exists(Path.Combine(skins, gun)))
                File.Copy(Path.Combine(skins, gun), into, true);
            else
                File.Copy(Path.Combine(Path.GetDirectoryName(valApi)!, "gun.png"), into, true);
        }

        var real = Environment.GetEnvironmentVariable("WAWP_CHECKS_GAME_DATA");
        if (string.IsNullOrEmpty(real) || !Directory.Exists(Path.Combine(real, "ranksimg")))
            return;

        foreach (var rank in Directory.GetFiles(Path.Combine(real, "ranksimg"), "*.png"))
            File.Copy(rank, Path.Combine(valApi, "ranksimg", Path.GetFileName(rank)), true);

        var agents = JsonSerializer.Deserialize<Dictionary<Guid, string>>(File.ReadAllText(Path.Combine(real, "agents.json")));
        for (var i = 0; i < Agents; i++)
        {
            foreach (var (id, name) in agents)
            {
                var picture = Path.Combine(real, "agentsimg", $"{id}.png");
                if (name != RealAgents[i] || !File.Exists(picture))
                    continue;
                File.Copy(picture, AgentImagePath(Path.GetDirectoryName(valApi)!, i), true);
                AgentNames[i] = name;
                break;
            }
        }
    }

    public static string AgentImagePath(string root, int i) =>
        Path.Combine(root, "ValAPI", "agentsimg", $"{AgentId(i)}.png");

    public static Guid AgentId(int i) => new($"00000000-0000-0000-0000-{i + 1:000000000000}");

    private static DrawingVisual Diamond(string colour)
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();
        var brush = (Brush)new BrushConverter().ConvertFromString(colour);
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(64, 8), true, true);
            g.PolyLineTo(new[] { new Point(120, 64), new Point(64, 120), new Point(8, 64) }, true, true);
        }
        dc.DrawGeometry(brush, new Pen(Brushes.White, 6), shape);
        return visual;
    }

    private static DrawingVisual Portrait(int i)
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();
        var hue = (byte)(40 + i * 20);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(hue, 90, (byte)(200 - i * 10))), null, new Rect(0, 0, 128, 128), 14, 14);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)), null, new Point(64, 52), 26, 30);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)), null, new Rect(24, 88, 80, 40), 20, 20);
        return visual;
    }

    // A map's picture, in the size WAWP downloads them: a dusk sky over a skyline.
    private static DrawingVisual MapStrip()
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();
        var sky = new LinearGradientBrush(Color.FromRgb(0x8C, 0x3A, 0x45), Color.FromRgb(0x2B, 0x1E, 0x3A), 90);
        dc.DrawRectangle(sky, null, new Rect(0, 0, 456, 100));
        var far = new SolidColorBrush(Color.FromArgb(120, 20, 14, 30));
        var near = new SolidColorBrush(Color.FromArgb(200, 14, 10, 22));
        int[] heights = { 34, 52, 40, 66, 30, 58, 44, 72, 36, 50, 62, 38 };
        for (var i = 0; i < heights.Length; i++)
        {
            dc.DrawRectangle(far, null, new Rect(i * 40 - 6, 100 - heights[i] - 12, 34, heights[i] + 12));
            dc.DrawRectangle(near, null, new Rect(i * 40 + 12, 100 - heights[(i + 5) % heights.Length] * 0.7, 30, 100));
        }
        return visual;
    }

    private static DrawingVisual RoundedBar()
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();
        dc.DrawRoundedRectangle(Brushes.Gray, null, new Rect(0, 0, 256, 72), 8, 8);
        return visual;
    }

    private static void Save(DrawingVisual visual, string path)
    {
        var bounds = visual.ContentBounds;
        var width = (int)Math.Ceiling(Math.Max(bounds.Right, 1));
        var height = (int)Math.Ceiling(Math.Max(bounds.Bottom, 1));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
