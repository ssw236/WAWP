using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NOWT.Helpers;

// Keeps NOWT up to date without running the installer. NOWT is a single file, so an update is
// a new copy of that file: it's downloaded from the release on GitHub, checked against the size
// and SHA-256 the release lists for it, and swapped in for the running one (Windows lets a
// running program be renamed, though not overwritten). The new copy is what starts next time,
// or right away when NOWT restarts itself.
//
// The installer is only needed when swapping the file isn't enough or isn't possible: the
// update needs a newer .NET than this copy runs on, or NOWT is installed somewhere it can't
// write to. NOWT then offers to run the installer, which goes through without questions.
public static class Updater
{
    private const string Repository = "https://github.com/ssw236/NOWT";
    private const string WaitForArgument = "--wait-for";
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(3);

    private static readonly HttpClient Http = CreateClient();
    private static readonly SemaphoreSlim Busy = new(1, 1);
    private static Timer _timer;
    private static Manifest _found;

    public static UpdateState State { get; } = new();

    // This copy's version, e.g. 1.10.0.
    public static Version Current { get; } = ReadCurrent();

    // Whether NOWT may restart itself now; set by the app (not while a match is shown, since
    // restarting would ask Riot for every player again).
    public static Func<bool> MayRestart { get; set; } = () => false;

    // Whether updates install by themselves; set by the app from its settings.
    public static Func<bool> Automatic { get; set; } = () => true;

    // A released version: its number, the .NET it runs on, and its files.
    public sealed record Manifest(Version Version, int Runtime, bool InstallerOnly, FileEntry Exe, FileEntry Installer);

    public sealed record FileEntry(long Size, string Sha256);

    public enum Plan
    {
        None,
        Replace,
        Installer
    }

    // Called when NOWT starts: clears what the last update left behind, checks now, and keeps
    // checking while NOWT stays open (it can sit in the tray for days).
    public static void Start()
    {
        Task.Run(CleanUp);
        _ = CheckAsync(restartWhenDone: true);
        _timer = new Timer(_ => _ = CheckAsync(), null, CheckEvery, CheckEvery);
    }

    // Looks for a newer release and, unless that's turned off, installs it. asked: the user
    // pressed a button for it, so it installs either way. restartWhenDone: NOWT was just opened,
    // so it restarts into the new version if it may.
    public static async Task CheckAsync(bool restartWhenDone = false, bool asked = false)
    {
        if (!await Busy.WaitAsync(0).ConfigureAwait(false))
            return;
        try
        {
            if (State.Step == UpdateStep.Ready)
            {
                if (restartWhenDone || asked)
                    RestartIfReady(asked);
                return;
            }

            State.Checking = true;
            State.Problem = null;
            var (reached, manifest) = await FetchManifestAsync().ConfigureAwait(false);
            if (!reached)
            {
                State.Problem = "Couldn't reach GitHub to check for updates.";
                return;
            }

            _found = manifest;
            switch (Decide(Current, manifest, Environment.Version.Major, Packaged))
            {
                case Plan.None:
                    State.Set(UpdateStep.UpToDate, null);
                    break;
                case Plan.Installer:
                    State.Set(UpdateStep.NeedsInstaller, manifest.Version);
                    break;
                case Plan.Replace when !asked && !Automatic():
                    State.Set(UpdateStep.Available, manifest.Version);
                    break;
                case Plan.Replace:
                    await ReplaceAsync(manifest).ConfigureAwait(false);
                    if (restartWhenDone || asked)
                        RestartIfReady(asked);
                    break;
            }
        }
        catch (Exception e)
        {
            Constants.Log?.Error("Updater: check failed: {e}", e);
            // Left to try again with a click.
            if (State.Step == UpdateStep.Downloading)
                State.Set(UpdateStep.Available, _found?.Version);
            State.Problem = "The update didn't go through: " + e.Message;
        }
        finally
        {
            State.Checking = false;
            Busy.Release();
        }
    }

    // What the update chip does when clicked: restart into a version that's ready, install one
    // that's waiting, or run the installer when that's the only way.
    public static async Task ActAsync()
    {
        switch (State.Step)
        {
            case UpdateStep.Ready:
                RestartIfReady(true);
                break;
            case UpdateStep.Available:
                await CheckAsync(asked: true).ConfigureAwait(false);
                break;
            case UpdateStep.NeedsInstaller:
                await RunInstallerAsync().ConfigureAwait(false);
                break;
        }
    }

    // Restarts into the new version if one is swapped in and NOWT may restart now (always, when
    // the user asked). Returns whether it's restarting.
    public static bool RestartIfReady(bool asked = false)
    {
        if (State.Step != UpdateStep.Ready || !(asked || MayRestart()))
            return false;
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            start.ArgumentList.Add(WaitForArgument);
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            using var started = Process.Start(start);
            Constants.Log?.Information("Updater: restarting into {Version}", State.Version);
        }
        catch (Exception e)
        {
            Constants.Log?.Error("Updater: couldn't restart: {e}", e);
            State.Problem = "NOWT couldn't restart itself. Close and open it to finish updating.";
            return false;
        }
        Application.Current?.Dispatcher.InvokeAsync(Tray.Exit);
        return true;
    }

    // In a copy started by RestartIfReady: waits for the copy it replaces to close, so this one
    // isn't taken for a second copy.
    public static void WaitForPreviousCopy(string[] arguments)
    {
        var at = Array.IndexOf(arguments, WaitForArgument);
        if (at < 0 || at + 1 >= arguments.Length || !int.TryParse(arguments[at + 1], out var id))
            return;
        try
        {
            using var previous = Process.GetProcessById(id);
            if (!previous.WaitForExit(15000))
                Constants.Log?.Warning("Updater: the copy being replaced is still running");
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already closed.
        }
    }

    // What to do about a release: nothing if it isn't newer; swap the file in; or run the
    // installer when the release needs another .NET, says only the installer will do, or this
    // copy isn't the single file the release has (a development build).
    public static Plan Decide(Version current, Manifest manifest, int runtime, bool packaged)
    {
        if (manifest is null || manifest.Version <= current)
            return Plan.None;
        if (!packaged)
            return Plan.None;
        if (manifest.InstallerOnly || manifest.Runtime != runtime || manifest.Exe is null)
            return manifest.Installer is null ? Plan.None : Plan.Installer;
        return Plan.Replace;
    }

    // Reads a release's update.json. Returns null unless every part of it is as expected:
    // NOWT builds the download addresses itself and only takes numbers and hashes from it.
    public static Manifest ParseManifest(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json.TrimStart('﻿'));
            var root = document.RootElement;
            if (!Version.TryParse(root.GetProperty("version").GetString(), out var version) || version.Build < 0)
                return null;
            var runtime = root.GetProperty("runtime").GetInt32();
            var installerOnly =
                root.TryGetProperty("installerOnly", out var only) && only.ValueKind == JsonValueKind.True;
            var exe = Entry(root, "exe");
            var installer = Entry(root, "installer");
            if (exe is null && installer is null)
                return null;
            return new Manifest(new Version(version.Major, version.Minor, version.Build), runtime, installerOnly, exe, installer);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or System.Collections.Generic.KeyNotFoundException)
        {
            return null;
        }
    }

    private static FileEntry Entry(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var entry) || entry.ValueKind != JsonValueKind.Object)
            return null;
        var size = entry.GetProperty("size").GetInt64();
        var hash = entry.GetProperty("sha256").GetString() ?? "";
        const long largest = 500L * 1024 * 1024;
        return size is > 0 and <= largest && hash.Length == 64 && hash.All(Uri.IsHexDigit) ? new FileEntry(size, hash) : null;
    }

    // Whether the file is exactly the one the release lists.
    public static bool Matches(string path, FileEntry expected)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != expected.Size)
            return false;
        using var stream = file.OpenRead();
        return Convert.ToHexString(SHA256.HashData(stream)).Equals(expected.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    // Puts the new file where the running one is. The running one is renamed out of the way
    // (it can't be overwritten while it runs) and removed the next time NOWT starts. If the new
    // file can't be put in place, the old one goes back.
    public static void Swap(string current, string replacement)
    {
        var old = current + ".old";
        File.Delete(old);
        File.Move(current, old);
        try
        {
            File.Move(replacement, current);
        }
        catch
        {
            File.Move(old, current);
            throw;
        }
    }

    private static async Task ReplaceAsync(Manifest manifest)
    {
        State.Set(UpdateStep.Downloading, manifest.Version);
        var staged = Path.Combine(Folder, $"NOWT-{manifest.Version}.exe");
        await DownloadAsync(manifest.Version, "NOWT.exe", manifest.Exe, staged).ConfigureAwait(false);

        // The file must also say it's the version the release claims.
        var product = FileVersionInfo.GetVersionInfo(staged).ProductVersion ?? "";
        if (!Version.TryParse(product.Split('+', '-')[0], out var built) || built != manifest.Version)
        {
            File.Delete(staged);
            throw new InvalidDataException($"The download is version {product}, not {manifest.Version}.");
        }

        try
        {
            Swap(Environment.ProcessPath!, staged);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            // Installed where NOWT can't write (for everyone on this PC, say): the installer
            // can ask for the rights it needs.
            Constants.Log?.Information("Updater: can't replace NOWT.exe here ({Message}); the installer is needed", e.Message);
            File.Delete(staged);
            State.Set(manifest.Installer is null ? UpdateStep.UpToDate : UpdateStep.NeedsInstaller, manifest.Version);
            return;
        }
        Constants.Log?.Information("Updater: {Version} is in place and starts next time", manifest.Version);
        State.Set(UpdateStep.Ready, manifest.Version);
    }

    private static async Task RunInstallerAsync()
    {
        if (!await Busy.WaitAsync(0).ConfigureAwait(false))
            return;
        try
        {
            var manifest = _found;
            if (manifest?.Installer is null)
                return;
            State.Problem = null;
            State.Set(UpdateStep.Downloading, manifest.Version);
            var installer = Path.Combine(Folder, $"NOWT-Installer-{manifest.Version}.exe");
            await DownloadAsync(manifest.Version, "NOWT-Installer.exe", manifest.Installer, installer).ConfigureAwait(false);
            // Silent: no pages to click through. It closes this copy and starts the new one.
            using var started = Process.Start(
                new ProcessStartInfo(installer) { UseShellExecute = true, Arguments = "/SILENT /NORESTART" }
            );
            Constants.Log?.Information("Updater: running the installer for {Version}", manifest.Version);
            Application.Current?.Dispatcher.InvokeAsync(Tray.Exit);
        }
        catch (Exception e)
        {
            Constants.Log?.Error("Updater: the installer didn't run: {e}", e);
            State.Set(UpdateStep.NeedsInstaller, _found?.Version);
            State.Problem = "The installer didn't run: " + e.Message;
        }
        finally
        {
            Busy.Release();
        }
    }

    // The latest release's update.json. reached is false when GitHub couldn't be asked; a
    // release without the file (from before NOWT updated itself) counts as nothing newer.
    private static async Task<(bool Reached, Manifest Manifest)> FetchManifestAsync()
    {
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var response = await Http
                .GetAsync($"{Repository}/releases/latest/download/update.json", cancel.Token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return (true, null);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(cancel.Token).ConfigureAwait(false);
            var manifest = json.Length > 16384 ? null : ParseManifest(json);
            if (manifest is null)
                Constants.Log?.Warning("Updater: the latest release's update.json isn't usable");
            return (true, manifest);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            Constants.Log?.Information("Updater: couldn't check for updates: {Message}", e.Message);
            return (false, null);
        }
    }

    // Downloads one of a release's files and keeps it only if its size and SHA-256 are the ones
    // the release lists.
    private static async Task DownloadAsync(Version version, string name, FileEntry expected, string saveAs)
    {
        Directory.CreateDirectory(Folder);
        var part = saveAs + ".part";
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var response = await Http
                .GetAsync($"{Repository}/releases/download/v{version}/{name}", HttpCompletionOption.ResponseHeadersRead, cancel.Token)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using (var file = File.Create(part))
            await using (var body = await response.Content.ReadAsStreamAsync(cancel.Token).ConfigureAwait(false))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await body.ReadAsync(buffer, cancel.Token).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > expected.Size)
                        throw new InvalidDataException($"{name} is larger than the release says.");
                    await file.WriteAsync(buffer.AsMemory(0, read), cancel.Token).ConfigureAwait(false);
                }
            }
            if (!Matches(part, expected))
                throw new InvalidDataException($"{name} isn't the file the release lists.");
            File.Move(part, saveAs, true);
        }
        finally
        {
            File.Delete(part);
        }
    }

    // Removes the copy the last update replaced, and downloads left over. The replaced copy may
    // still be closing, so it's tried a few times.
    private static void CleanUp()
    {
        try
        {
            if (Packaged && Environment.ProcessPath is { } path)
            {
                var old = path + ".old";
                for (var attempt = 0; attempt < 10 && File.Exists(old); attempt++)
                {
                    try
                    {
                        File.Delete(old);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        Thread.Sleep(1000);
                    }
                }
            }
            if (Directory.Exists(Folder))
                foreach (var file in Directory.GetFiles(Folder))
                    File.Delete(file);
        }
        catch (Exception e)
        {
            Constants.Log?.Warning("Updater: couldn't clean up after the last update: {Message}", e.Message);
        }
    }

    private static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NOWT", "update");

    // Released copies are one file with everything inside, so the code has no file of its own.
    private static bool Packaged => string.IsNullOrEmpty(typeof(Updater).Assembly.Location);

    private static Version ReadCurrent()
    {
        var text =
            typeof(Updater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        return Version.TryParse(text.Split('+', '-')[0], out var version) && version.Build >= 0
            ? new Version(version.Major, version.Minor, version.Build)
            : new Version(0, 0, 0);
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NOWT-updater");
        return client;
    }
}

public enum UpdateStep
{
    Unknown,
    UpToDate,
    Available,
    Downloading,
    Ready,
    NeedsInstaller
}

// Where the update stands, for the chip in the top bar and the settings page.
[INotifyPropertyChanged]
public partial class UpdateState
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Chip))]
    [NotifyPropertyChangedFor(nameof(ChipHint))]
    [NotifyPropertyChangedFor(nameof(CanAct))]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private UpdateStep _step;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Chip))]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private string _version;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private bool _checking;

    // What went wrong with the last check or update, if anything.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private string _problem;

    public void Set(UpdateStep step, Version version)
    {
        Version = version?.ToString();
        Step = step;
    }

    // The chip's words; null when there's nothing to show.
    public string Chip =>
        Step switch
        {
            UpdateStep.Downloading => $"Updating to {Version}…",
            UpdateStep.Ready => "Restart to update",
            UpdateStep.Available => $"Update to {Version}",
            UpdateStep.NeedsInstaller => $"Install {Version}",
            _ => null
        };

    public string ChipHint =>
        Step switch
        {
            UpdateStep.Ready => $"NOWT {Version} is ready. Click to restart into it now; otherwise it starts the next time you open NOWT.",
            UpdateStep.Available => "A newer NOWT is out. Click to update.",
            UpdateStep.NeedsInstaller => "This update needs the installer. Click to run it: it goes through by itself and reopens NOWT.",
            _ => null
        };

    public bool CanAct => Step is UpdateStep.Ready or UpdateStep.Available or UpdateStep.NeedsInstaller;

    // One line for the settings page.
    public string Summary =>
        Checking && Step is UpdateStep.Unknown or UpdateStep.UpToDate
            ? "Checking for updates…"
            : Problem
                ?? Step switch
                {
                    UpdateStep.UpToDate => "You have the latest version.",
                    UpdateStep.Available => $"Version {Version} is out.",
                    UpdateStep.Downloading => $"Downloading version {Version}…",
                    UpdateStep.Ready => $"Version {Version} is ready and starts the next time NOWT opens.",
                    UpdateStep.NeedsInstaller => $"Version {Version} is out and needs the installer.",
                    _ => "Not checked yet."
                };
}
