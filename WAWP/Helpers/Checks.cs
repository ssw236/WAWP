using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using RestSharp;

namespace WAWP.Helpers;

public class Checks
{
    public static async Task<bool> CheckLoginAsync()
    {
        if (Constants.Region == null || Constants.Ppuuid == Guid.Empty)
            return false;
        var client = new RestClient(
            $"https://pd.{Constants.Region}.a.pvp.net/account-xp/v1/players/{Constants.Ppuuid}"
        ); 

        var request = new RestRequest()
            .AddHeader("Authorization", $"Bearer {Constants.AccessToken}")
            .AddHeader("X-Riot-Entitlements-JWT", Constants.EntitlementToken)
            .AddHeader("X-Riot-ClientPlatform", Constants.Platform)
            .AddHeader("X-Riot-ClientVersion", Constants.Version);
        var response = await client.ExecuteGetAsync(request).ConfigureAwait(false);
        if (response.IsSuccessful)
            return true;
        Constants.Log.Warning(
            "CheckLoginAsync() failed. Response: {Response}",
            response.ErrorException
        );
        return false;
    }

    public static async Task<bool> CheckLocalAsync()
    {
        var lockfileLocation =
            $@"{Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)}\Riot Games\Riot Client\Config\lockfile";

        if (!File.Exists(lockfileLocation))
            // Constants.Log.Warning("Valorant Not detected");
            return false;

        string[] parts;
        try
        {
            await using var file = new FileStream(lockfileLocation, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file, Encoding.UTF8);
            parts = (await reader.ReadToEndAsync().ConfigureAwait(false)).Trim().Split(':');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        if (!ValidClientEntry(parts)) return false;
        Constants.Port = parts[2];
        Constants.LPassword = parts[3];
        return true;
    }

    public static bool ValidClientEntry(string[] parts) =>
        parts is { Length: >= 5 } && ushort.TryParse(parts[2], out var port) && port > 0
        && !string.IsNullOrWhiteSpace(parts[3]);

    public static bool GameRunning()
    {
        var processes = System.Diagnostics.Process.GetProcessesByName("VALORANT-Win64-Shipping");
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    public static bool ActiveState(LiveMatch.GameState state) =>
        state is LiveMatch.GameState.AgentSelect or LiveMatch.GameState.InGame;

    public sealed record DetectedMatch(Guid Account, Guid Id, bool Pregame, long SeenAt)
    {
        public bool IsFresh(Guid account, long now) =>
            account != Guid.Empty && Account == account && Id != Guid.Empty && now - SeenAt is >= 0 and < 5000;
    }

    public static async Task<DetectedMatch> FindMatchAsync(bool pregameFirst = false)
    {
        var account = Constants.Ppuuid;
        var paths = pregameFirst ? new[] { "pregame", "core-game" } : new[] { "core-game", "pregame" };
        foreach (var path in paths)
        {
            var url = $"https://glz-{Constants.Shard}-1.{Constants.Region}.a.pvp.net/{path}/v1/players/{Constants.Ppuuid}";
            if (RateLimit.Holds(url)) continue;
            using var client = new RestClient(url);
            var request = new RestRequest();
            Login.AddAuthToRequest(request);
            var response = await client.ExecuteGetAsync<Objects.MatchIDResponse>(request).ConfigureAwait(false);
            if (account != Constants.Ppuuid) return null;
            if (!RateLimit.Note(response, url) && response.IsSuccessful && response.Data is { } data
                && data.MatchId != Guid.Empty && (data.Subject == Guid.Empty || data.Subject == account))
                return new DetectedMatch(account, data.MatchId, path == "pregame", Environment.TickCount64);
        }
        return null;
    }
}
