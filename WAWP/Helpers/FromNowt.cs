using System;
using System.Configuration;
using System.IO;
using System.Linq;

namespace WAWP.Helpers;

// WAWP used to be called NOWT. The first time WAWP starts, it brings over what NOWT kept: your
// settings and where its window was. It copies rather than moves, so a NOWT that's still installed
// keeps working, and it never overwrites what WAWP already has.
public static class FromNowt
{
    // Where NOWT kept its settings: Windows puts them under the app's company name, then its own.
    private const string OldCompany = "Soneliem,PWall";

    // Runs before anything reads the settings.
    public static void CarryOver()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Try(() => CopyIfMissing(
            Path.Combine(local, "NOWT", "placement.config"),
            Path.Combine(local, "WAWP", "placement.config"),
            text => text));
        Try(() =>
        {
            var settings = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal).FilePath;
            var newest = NewestOldSettings(Path.Combine(local, OldCompany));
            // The settings are filed under the app's code name, which changed with it.
            CopyIfMissing(newest, settings, text => text.Replace("NOWT.Properties.Settings", "WAWP.Properties.Settings"));
        });
    }

    // NOWT's most recently saved settings, of any version or copy of it, or null.
    public static string NewestOldSettings(string companyFolder)
    {
        if (!Directory.Exists(companyFolder))
            return null;
        return Directory.GetDirectories(companyFolder, "NOWT*")
            .SelectMany(folder => Directory.GetFiles(folder, "user.config", SearchOption.AllDirectories))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    public static void CopyIfMissing(string from, string to, Func<string, string> change)
    {
        if (from is null || !File.Exists(from) || File.Exists(to))
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.WriteAllText(to, change(File.ReadAllText(from)));
    }

    // Never keeps WAWP from starting: at worst you set things up again.
    private static void Try(Action step)
    {
        try
        {
            step();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ConfigurationException)
        {
        }
    }
}
