using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WAWP.Helpers;

// WAWP updates itself by swapping its one file, so what the installer wrote (the name, version
// and icon in Windows' list of apps, and the uninstall shortcut) stays as it was on the day it
// was installed. This brings it up to date, and has Windows show the new icon.
public static class InstallEntry
{
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NOWT_is1";

    public static void Refresh()
    {
        try
        {
            if (Environment.ProcessPath is not { } exe) return;
            var shortcuts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "WAWP");
            var uninstall = Path.Combine(shortcuts, "Uninstall WAWP.lnk");
            if (!Update(UninstallKey, exe, Updater.Current.ToString(3))) return;
            SetIcon(uninstall, exe);
            foreach (var path in new[] { exe, Path.Combine(shortcuts, "WAWP.lnk"), uninstall })
                SHChangeNotify(ItemUpdated, PathAndFlush, path, IntPtr.Zero);
            SHChangeNotify(IconsChanged, 0, null, IntPtr.Zero);
        }
        catch (Exception e)
        {
            Constants.Log.Warning("Could not update WAWP's entry in Windows' apps: {Message}", e.Message);
        }
    }

    // Returns whether anything was out of date. Only the installed copy changes it, not one run
    // from another folder; an installation for all users is left to the installer.
    public static bool Update(string key, string exe, string version)
    {
        using var entry = Registry.CurrentUser.OpenSubKey(key, writable: true);
        if (entry?.GetValue("InstallLocation") is not string folder || string.IsNullOrWhiteSpace(folder)
            || !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), Path.GetDirectoryName(exe),
                StringComparison.OrdinalIgnoreCase))
            return false;
        var changed = false;
        foreach (var (name, value) in new[] { ("DisplayIcon", exe), ("DisplayVersion", version), ("DisplayName", $"WAWP {version}") })
        {
            if (entry.GetValue(name) as string == value) continue;
            entry.SetValue(name, value);
            changed = true;
        }
        return changed;
    }

    private static void SetIcon(string shortcut, string exe)
    {
        if (!File.Exists(shortcut) || Type.GetTypeFromProgID("WScript.Shell") is not { } type) return;
        dynamic shell = Activator.CreateInstance(type);
        var link = shell.CreateShortcut(shortcut);
        link.IconLocation = exe + ",0";
        link.Save();
    }

    private const int ItemUpdated = 0x2000;
    private const int IconsChanged = 0x08000000;
    private const uint PathAndFlush = 0x1005;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int change, uint flags, string item, IntPtr other);
}
