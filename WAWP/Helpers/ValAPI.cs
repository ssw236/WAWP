using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using RestSharp;
using WAWP.Objects;
using Settings = WAWP.Properties.Settings;

namespace WAWP.Helpers;

public static class ValApi
{
    // The startup check of the cached game data. Lookups wait for it, so on first launch
    // (or after a game update) they don't read files that are still being downloaded.
    private static Task _startupUpdate = Task.CompletedTask;

    public static void StartUpdate() => _startupUpdate = Task.Run(async () =>
    {
        try { MapImages.Migrate(); }
        catch (Exception ex) { Constants.Log?.Warning("Map cache migration skipped: {Reason}", ex.Message); }
        await CheckAndUpdateJsonAsync().ConfigureAwait(false);
    });

    public static Task WaitForStartupUpdateAsync() =>
        Task.WhenAny(_startupUpdate, Task.Delay(TimeSpan.FromSeconds(60)));

    private static readonly RestClient Client;
    private static readonly RestClient MediaClient;

    private static Urls _mapsInfo;
    private static Urls _agentsInfo;
    private static Urls _ranksInfo;
    private static Urls _versionInfo;
    private static Urls _skinsInfo;
    private static Urls _cardsInfo;
    private static Urls _spraysInfo;
    private static Urls _gamemodeInfo;
    private static Urls _titlesInfo;
    private static List<Urls> _allInfo;

    private static readonly Dictionary<string, string> ValApiLanguages =
        new()
        {
            { "ar", "ar-AE" },
            { "de", "de-DE" },
            { "en", "en-US" },
            { "es", "es-ES" },
            { "fr", "fr-FR" },
            { "id", "id-ID" },
            { "it", "it-IT" },
            { "ja", "ja-JP" },
            { "ko", "ko-KR" },
            { "pl", "pl-PL" },
            { "pt", "pt-BR" },
            { "ru", "ru-RU" },
            { "th", "th-TH" },
            { "tr", "tr-TR" },
            { "vi", "vi-VN" },
            { "zh", "zh-CN" }
        };

    static ValApi()
    {
        Client = new RestClient("https://valorant-api.com/v1");
        MediaClient = new RestClient();
    }

    private static async Task<RestResponse<T>> Fetch<T>(string url)
    {
        var request = new RestRequest(url);
        return await Client.ExecuteGetAsync<T>(request).ConfigureAwait(false);
    }

    private static async Task<string> GetValApiVersionAsync()
    {
        var response = await Fetch<VapiVersionResponse>("/version");
        return !response.IsSuccessful ? null : response.Data.Data.BuildDate;
    }

    // The language names come in, and the one the names kept on this PC are in. Copies from before
    // this was kept are taken to be in English.
    private static string NamesLanguage => ValApiLanguages.GetValueOrDefault(Settings.Default.Language, "en-US");
    private static string NamesLanguageFile => Path.Combine(Constants.LocalAppDataPath, "ValAPI", "language.txt");
    private static string KeptNamesLanguage => File.Exists(NamesLanguageFile) ? File.ReadAllText(NamesLanguageFile).Trim() : "en-US";

    private static async Task<string> GetLocalValApiVersionAsync()
    {
        if (!File.Exists(Constants.LocalAppDataPath + "\\ValAPI\\version.json"))
            return null;
        try
        {
            var lines = await File.ReadAllLinesAsync(
                    Constants.LocalAppDataPath + "\\ValAPI\\version.json"
                )
                .ConfigureAwait(false);
            return lines[1];
        }
        catch
        {
            return "";
        }
    }

    // Where the tall map pictures are kept, by map.
    public static string TallMapsFolder => Constants.LocalAppDataPath + "\\ValAPI\\mapsimg\\tall";

    // Most maps put the large art in tall/, but some training maps reverse the two.
    // Read only the PNG headers so choosing an image doesn't decode both 4K textures.
    public static Uri MapArtwork(Guid id, string dataFolder = null)
    {
        var folder = Path.Combine(dataFolder ?? Path.Combine(Constants.LocalAppDataPath, "ValAPI"), "mapsimg");
        var optimized = Path.Combine(folder, $"{id}.webp");
        if (MapImages.Available(optimized)) return new Uri(optimized);
        var wide = Path.Combine(folder, $"{id}.png");
        var tall = Path.Combine(folder, "tall", $"{id}.png");
        var a = Pixels(wide);
        var b = Pixels(tall);
        return a == 0 && b == 0 ? null : new Uri(b > a ? tall : wide);
    }

    private static long Pixels(string path)
    {
        if (!File.Exists(path)) return 0;
        try
        {
            using var file = File.OpenRead(path);
            Span<byte> header = stackalloc byte[24];
            file.ReadExactly(header);
            if (BinaryPrimitives.ReadUInt64BigEndian(header) != 0x89504E470D0A1A0AUL
                || !header[12..16].SequenceEqual("IHDR"u8)) return 0;
            var width = BinaryPrimitives.ReadInt32BigEndian(header[16..]);
            var height = BinaryPrimitives.ReadInt32BigEndian(header[20..]);
            return width > 0 && height > 0 ? (long)width * height : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static Task GetUrlsAsync()
    {
        var language = NamesLanguage;
        _mapsInfo = new Urls
        {
            Name = "Maps",
            Filepath = Constants.LocalAppDataPath + "\\ValAPI\\maps.json",
            Url = $"/maps?language={language}"
        };
        _agentsInfo = new Urls
        {
            Name = "Agents",
            Filepath = Constants.LocalAppDataPath + "\\ValAPI\\agents.json",
            Url = $"/agents?language={language}"
        };
        _skinsInfo = new Urls
        {
            Name = "Skins",
            Filepath = Constants.LocalAppDataPath + "\\ValAPI\\skinchromas.json",
            Url = $"/weapons/skinchromas?language={language}"
        };
        _cardsInfo = new Urls
        {
            Name = "Cards",
            Filepath = Constants.LocalAppDataPath + "\\ValAPI\\cards.json",
            Url = $"/playercards?language={language}"
        };
        _spraysInfo = new Urls
        {
            Name = "Sprays",
            Filepath = Constants.LocalAppDataPath + "\\ValAPI\\sprays.json",
            Url = $"/sprays?language={language}"
        };
        _ranksInfo = new Urls
        {
            Name = "Ranks",
            Filepath = Constants.LocalAppDataPath + "\\ValAPI\\competitivetiers.json",
            Url = $"/competitivetiers?language={language}"
        };
        _versionInfo = new Urls
        {
            Name = "Version",
            Filepath = Constants.LocalAppDataPath + "\\ValAPI\\version.json",
            Url = "/version"
        };
        _gamemodeInfo = new Urls
        {
            Name = "Gamemode",
            Filepath = Constants.LocalAppDataPath + "\\ValAPI\\gamemode.json",
            Url = $"/gamemodes?language={language}"
        };
        _titlesInfo = new Urls
        {
            Name = "Titles",
            Filepath = Constants.LocalAppDataPath + "\\ValAPI\\titles.json",
            Url = $"/playertitles?language={language}"
        };
        _allInfo = new List<Urls>
        {
            _mapsInfo,
            _agentsInfo,
            _ranksInfo,
            _versionInfo,
            _skinsInfo,
            _cardsInfo,
            _spraysInfo,
            _gamemodeInfo,
            _titlesInfo
        };
        return Task.CompletedTask;
    }

    public static async Task UpdateFilesAsync()
    {
        try
        {
            await GetUrlsAsync().ConfigureAwait(false);
            if (!Directory.Exists(Constants.LocalAppDataPath + "\\ValAPI"))
                Directory.CreateDirectory(Constants.LocalAppDataPath + "\\ValAPI");

            var (language, started) = (NamesLanguage, DateTime.UtcNow);

            async Task UpdateVersion()
            {
                var versionRequest = new RestRequest(_versionInfo.Url);
                var versionResponse = await Client
                    .ExecuteGetAsync<VapiVersionResponse>(versionRequest)
                    .ConfigureAwait(false);
                if (!versionResponse.IsSuccessful)
                {
                    Constants.Log.Error(
                        "updateVersion Failed, Response:{error}",
                        versionResponse.ErrorException
                    );
                    return;
                }
                string[] lines =
                {
                    versionResponse.Data?.Data.RiotClientVersion,
                    versionResponse.Data?.Data.BuildDate
                };
                await File.WriteAllLinesAsync(_versionInfo.Filepath, lines).ConfigureAwait(false);
            }

            async Task UpdateMapsDictionary()
            {
                var mapsResponse = await Fetch<ValApiMapsResponse>(_mapsInfo.Url);
                if (!mapsResponse.IsSuccessful)
                {
                    Constants.Log.Error(
                        "updateMapsDictionary Failed, Response:{error}",
                        mapsResponse.ErrorException
                    );
                    return;
                }
                Dictionary<string, ValMap> mapsDictionary = new();
                if (!Directory.Exists(Constants.LocalAppDataPath + "\\ValAPI\\mapsimg"))
                    Directory.CreateDirectory(Constants.LocalAppDataPath + "\\ValAPI\\mapsimg");
                Directory.CreateDirectory(TallMapsFolder);
                if (mapsResponse.Data?.Data != null)
                    foreach (var map in mapsResponse.Data.Data)
                    {
                        mapsDictionary.TryAdd(
                            map.MapUrl,
                            new ValMap { Name = map.DisplayName, UUID = map.Uuid }
                        );
                        try
                        {
                            async Task<byte[]> Download(Uri url) => url == null ? null
                                : await MediaClient.DownloadDataAsync(new RestRequest(url)).ConfigureAwait(false);
                            var wide = await Download(map.ListViewIcon).ConfigureAwait(false);
                            var tall = await Download(map.ListViewIconTall).ConfigureAwait(false);
                            if (!MapImages.Store(map.Uuid, wide, tall))
                                Constants.Log.Warning("No full HD artwork for {Map}", map.DisplayName);
                        }
                        catch (Exception ex) { Constants.Log.Warning("Map update skipped: {Reason}", ex.Message); }
                    }

                await File.WriteAllTextAsync(
                        _mapsInfo.Filepath,
                        JsonSerializer.Serialize(mapsDictionary)
                    )
                    .ConfigureAwait(false);
            }

            async Task UpdateAgentsDictionary()
            {
                var agentsResponse = await Fetch<ValApiAgentsResponse>(_agentsInfo.Url);
                if (!agentsResponse.IsSuccessful)
                {
                    Constants.Log.Error(
                        "updateAgentsDictionary Failed, Response:{error}",
                        agentsResponse.ErrorException
                    );
                    return;
                }
                Dictionary<Guid, string> agentsDictionary = new();
                if (!Directory.Exists(Constants.LocalAppDataPath + "\\ValAPI\\agentsimg"))
                    Directory.CreateDirectory(Constants.LocalAppDataPath + "\\ValAPI\\agentsimg");
                if (agentsResponse.Data != null)
                    foreach (var agent in agentsResponse.Data.Data)
                    {
                        agentsDictionary.TryAdd(agent.Uuid, agent.DisplayName);

                        var fileName =
                            Constants.LocalAppDataPath + $"\\ValAPI\\agentsimg\\{agent.Uuid}.png";
                        var request = new RestRequest(agent.DisplayIcon);
                        var response = await MediaClient
                            .DownloadDataAsync(request)
                            .ConfigureAwait(false);
                        if (response != null)
                            await File.WriteAllBytesAsync(fileName, response).ConfigureAwait(false);
                    }

                await File.WriteAllTextAsync(
                        _agentsInfo.Filepath,
                        JsonSerializer.Serialize(agentsDictionary)
                    )
                    .ConfigureAwait(false);
            }

            async Task UpdateSkinsDictionary()
            {
                var skinsResponse = await Fetch<ValApiSkinsResponse>(_skinsInfo.Url);
                if (!skinsResponse.IsSuccessful)
                {
                    Constants.Log.Error(
                        "updateSkinsDictionary Failed, Response:{error}",
                        skinsResponse.ErrorException
                    );
                    return;
                }
                Dictionary<Guid, ValNameImage> skinsDictionary = new();
                if (skinsResponse.Data != null)
                    foreach (var skin in skinsResponse.Data.Data)
                        skinsDictionary.TryAdd(
                            skin.Uuid,
                            new ValNameImage { Name = skin.DisplayName, Image = skin.FullRender }
                        );
                await File.WriteAllTextAsync(
                        _skinsInfo.Filepath,
                        JsonSerializer.Serialize(skinsDictionary)
                    )
                    .ConfigureAwait(false);
            }

            async Task UpdateCardsDictionary()
            {
                var cardsResponse = await Fetch<ValApiCardsResponse>(_cardsInfo.Url);
                if (!cardsResponse.IsSuccessful)
                {
                    Constants.Log.Error(
                        "updateCardsDictionary Failed, Response:{error}",
                        cardsResponse.ErrorException
                    );
                    return;
                }
                Dictionary<Guid, ValCard> cardsDictionary = new();
                if (cardsResponse.Data != null)
                    foreach (var card in cardsResponse.Data.Data)
                        cardsDictionary.TryAdd(
                            card.Uuid,
                            new ValCard
                            {
                                Name = card.DisplayName,
                                Image = card.DisplayIcon,
                                FullImage = card.LargeArt
                            }
                        );
                await File.WriteAllTextAsync(
                        _cardsInfo.Filepath,
                        JsonSerializer.Serialize(cardsDictionary)
                    )
                    .ConfigureAwait(false);
            }

            // Player titles, shown under the name on the lobby's cards.
            async Task UpdateTitlesDictionary()
            {
                var titlesResponse = await Fetch<ValApiTitlesResponse>(_titlesInfo.Url);
                if (!titlesResponse.IsSuccessful)
                {
                    Constants.Log.Error(
                        "UpdateTitlesDictionary Failed, Response:{error}",
                        titlesResponse.ErrorException
                    );
                    return;
                }
                Dictionary<Guid, string> titles = new();
                foreach (var title in titlesResponse.Data?.Data ?? Array.Empty<ValApiTitle>())
                    if (!string.IsNullOrWhiteSpace(title.TitleText))
                        titles.TryAdd(title.Uuid, title.TitleText);
                await File.WriteAllTextAsync(_titlesInfo.Filepath, JsonSerializer.Serialize(titles))
                    .ConfigureAwait(false);
            }

            async Task UpdateSpraysDictionary()
            {
                var spraysResponse = await Fetch<ValApiSpraysResponse>(_spraysInfo.Url);
                if (!spraysResponse.IsSuccessful)
                {
                    Constants.Log.Error(
                        "updateSpraysDictionary Failed, Response:{error}",
                        spraysResponse.ErrorException
                    );
                    return;
                }
                Dictionary<Guid, ValNameImage> spraysDictionary = new();
                if (spraysResponse.Data != null)
                    foreach (var spray in spraysResponse.Data.Data)
                        spraysDictionary.TryAdd(
                            spray.Uuid,
                            new ValNameImage
                            {
                                Name = spray.DisplayName,
                                Image = spray.FullTransparentIcon
                            }
                        );
                await File.WriteAllTextAsync(
                        _spraysInfo.Filepath,
                        JsonSerializer.Serialize(spraysDictionary)
                    )
                    .ConfigureAwait(false);
            }

            async Task UpdateRanksDictionary()
            {
                var ranksRequest = new RestRequest(_ranksInfo.Url);
                var ranksResponse = await Client
                    .ExecuteGetAsync<ValApiRanksResponse>(ranksRequest)
                    .ConfigureAwait(false);
                if (!ranksResponse.IsSuccessful)
                {
                    Constants.Log.Error(
                        "updateRanksDictionary Failed, Response:{error}",
                        ranksResponse.ErrorException
                    );
                    return;
                }
                Dictionary<int, string> ranksDictionary = new();
                if (!Directory.Exists(Constants.LocalAppDataPath + "\\ValAPI\\ranksimg"))
                    Directory.CreateDirectory(Constants.LocalAppDataPath + "\\ValAPI\\ranksimg");
                if (ranksResponse.Data != null)
                    foreach (var rank in ranksResponse.Data.Data.Last().Tiers)
                    {
                        var tier = rank.TierTier;
                        ranksDictionary.TryAdd(tier, rank.TierName);

                        switch (tier)
                        {
                            case 1
                            or 2:
                                continue;
                            case 0:
                            {
                                // File.Copy(Directory.GetCurrentDirectory() + "\\Assets\\0.png",
                                //     Constants.LocalAppDataPath + "\\ValAPI\\ranksimg\\0.png", true);

                                const string imagePath = "pack://application:,,,/Assets/0.png";
                                var imageInfo = Application.GetResourceStream(new Uri(imagePath));
                                using var ms = new MemoryStream();
                                if (imageInfo != null)
                                {
                                    await imageInfo.Stream.CopyToAsync(ms);
                                    var imageBytes = ms.ToArray();
                                    await File.WriteAllBytesAsync(
                                        Constants.LocalAppDataPath + "\\ValAPI\\ranksimg\\0.png",
                                        imageBytes
                                    );
                                }

                                continue;
                            }
                        }

                        var fileName =
                            Constants.LocalAppDataPath + $"\\ValAPI\\ranksimg\\{tier}.png";

                        var request = new RestRequest(rank.LargeIcon);
                        var response = await MediaClient
                            .DownloadDataAsync(request)
                            .ConfigureAwait(false);

                        // if (response.IsCompletedSuccessfully)
                        if (response != null)
                            await File.WriteAllBytesAsync(fileName, response).ConfigureAwait(false);
                    }

                await File.WriteAllTextAsync(
                        _ranksInfo.Filepath,
                        JsonSerializer.Serialize(ranksDictionary)
                    )
                    .ConfigureAwait(false);
            }

            async Task UpdateGamemodeDictionary()
            {
                var gameModeResponse = await Fetch<ValApiGamemodeResponse>(_gamemodeInfo.Url);
                if (!gameModeResponse.IsSuccessful)
                {
                    Constants.Log.Error(
                        "updateGamemodeDictionary Failed, Response:{error}",
                        gameModeResponse.ErrorException
                    );
                    return;
                }
                Dictionary<Guid, string> gamemodeDictionary = new();
                if (!Directory.Exists(Constants.LocalAppDataPath + "\\ValAPI\\gamemodeimg"))
                    Directory.CreateDirectory(Constants.LocalAppDataPath + "\\ValAPI\\gamemodeimg");
                if (gameModeResponse.Data != null)
                    foreach (var gamemode in gameModeResponse.Data.Data)
                    {
                        if (gamemode.DisplayIcon == null)
                            continue;
                        gamemodeDictionary.TryAdd(gamemode.Uuid, gamemode.DisplayName);

                        var fileName =
                            Constants.LocalAppDataPath
                            + $"\\ValAPI\\gamemodeimg\\{gamemode.Uuid}.png";
                        var request = new RestRequest(gamemode.DisplayIcon);
                        var response = await MediaClient
                            .DownloadDataAsync(request)
                            .ConfigureAwait(false);
                        if (response != null)
                            await File.WriteAllBytesAsync(fileName, response).ConfigureAwait(false);
                    }

                await File.WriteAllTextAsync(
                        _gamemodeInfo.Filepath,
                        JsonSerializer.Serialize(gamemodeDictionary)
                    )
                    .ConfigureAwait(false);
            }

            try
            {
                await Task.WhenAll(
                        UpdateVersion(),
                        UpdateRanksDictionary(),
                        UpdateAgentsDictionary(),
                        UpdateMapsDictionary(),
                        UpdateSkinsDictionary(),
                        UpdateCardsDictionary(),
                        UpdateSpraysDictionary(),
                        UpdateTitlesDictionary(),
                        UpdateGamemodeDictionary()
                    )
                    .ConfigureAwait(false);
                // Only once the names really came; otherwise the next start tries again.
                if (new[] { _agentsInfo, _mapsInfo }.All(kept => File.GetLastWriteTimeUtc(kept.Filepath) >= started.AddSeconds(-2)))
                    await File.WriteAllTextAsync(NamesLanguageFile, language).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Constants.Log.Error(
                    "updateGamemodeDictionary Parralel Tasks Failed, Response:{error}",
                    e
                );
            }
        }
        catch (Exception e)
        {
            Constants.Log.Error("UpdateFilesAsync Failed, Response:{error}", e);
        }
    }

    public static async Task CheckAndUpdateJsonAsync()
    {
        try
        {
            await GetUrlsAsync().ConfigureAwait(false);

            if (
                await GetValApiVersionAsync().ConfigureAwait(false)
                != await GetLocalValApiVersionAsync().ConfigureAwait(false)
            )
            {
                await UpdateFilesAsync().ConfigureAwait(false);
                return;
            }

            // Also once for copies from before the tall map pictures were kept.
            // And when WAWP's language has changed.
            if (_allInfo.Any(url => !File.Exists(url.Filepath)) || !Directory.Exists(TallMapsFolder)
                || KeptNamesLanguage != NamesLanguage)
                await UpdateFilesAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // ignored
        }
    }
}
