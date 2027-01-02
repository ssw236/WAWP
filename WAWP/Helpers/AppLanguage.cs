using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.Win32;
using WAWP.Properties;

namespace WAWP.Helpers;

// The language WAWP shows itself in: what was picked in the installer or the settings, else the
// language Windows is shown in, else English. The installer leaves its pick in the registry and
// offers what it finds there the next time it runs, so the settings keep it up to date too.
public static class AppLanguage
{
    public const string Key = @"Software\WAWP";
    public const string ValueName = "Language";

    // The languages there are Resources.*.resx files for. WAWP.iss offers the same ones.
    public static readonly string[] Supported =
    {
        "ar", "da", "de", "en", "es", "fa", "fr", "hi", "it", "ja",
        "ko", "nl", "pt", "ru", "sr", "sv", "tr", "vi", "zh"
    };

    // The first of these WAWP has: what was picked, what was in use, and Windows' own.
    public static string Choose(string picked, string saved, string windows) =>
        new[] { picked, saved, windows }
            .Select(code => code?.Trim().ToLowerInvariant())
            .FirstOrDefault(code => Supported.Contains(code)) ?? "en";

    // Its name in that language, e.g. "Deutsch".
    public static string NameOf(string code)
    {
        var culture = CultureInfo.GetCultureInfo(code);
        return culture.TextInfo.ToTitleCase(culture.NativeName);
    }

    // Called once, as WAWP starts.
    public static void Start()
    {
        var code = Choose(Picked, Settings.Default.Language, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        Use(code);
        var culture = new CultureInfo(code);
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    // Keeps the language for the next start.
    public static void Use(string code)
    {
        Settings.Default.Language = code;
        Settings.Default.Save();
        Picked = code;
    }

    private static string Picked
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(Key);
                return key?.GetValue(ValueName) as string;
            }
            catch (Exception) { return null; }
        }
        set
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(Key);
                if (key.GetValue(ValueName) as string != value)
                    key.SetValue(ValueName, value);
            }
            catch (Exception) { /* The setting still has it. */ }
        }
    }
}
