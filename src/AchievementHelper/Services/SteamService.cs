using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using AchievementHelper.Localization;
using AchievementHelper.Models;

namespace AchievementHelper.Services;

/// <summary>
/// Communicates with Steam Web API and public Steam Community endpoints.
/// </summary>
public sealed class SteamService
{
    private readonly ConcurrentDictionary<int, IReadOnlyList<SteamDlcInfo>> _dlcCache = new();
    public HttpClient Http { get; }

    /// <param name="handler">Replaces the connection in tests.</param>
    public SteamService(HttpMessageHandler? handler = null)
    {
        var cookies = new CookieContainer();
        var steamBase = new Uri("https://steamcommunity.com");
        var storeBase = new Uri("https://store.steampowered.com");
        foreach (var baseUri in new[] { steamBase, storeBase })
        {
            cookies.Add(baseUri, new Cookie("birthtime", "283996800"));
            cookies.Add(baseUri, new Cookie("lastagecheckage", "1-January-1979"));
            cookies.Add(baseUri, new Cookie("wants_mature_content", "1"));
            cookies.Add(baseUri, new Cookie("mature_content", "1"));
        }

        handler ??= new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            CookieContainer = cookies,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };

        Http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AchievementHelper/1.0");
    }

    public async Task<string> ResolveSteamId64Async(string profileInput, string? apiKey, CancellationToken ct = default)
    {
        var parsed = SteamIdentityResolver.ParseProfileInput(profileInput);
        if (parsed.Kind == SteamInputKind.Invalid)
            throw new SteamDataException(L.T("Introduce un SteamID64 válido, un enlace de perfil de Steam o un nombre personalizado (Vanity ID)."));

        if (parsed.Kind == SteamInputKind.SteamId64)
            return parsed.Value;

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            try
            {
                var url = $"https://api.steampowered.com/ISteamUser/ResolveVanityURL/v1/?key={Uri.EscapeDataString(apiKey.Trim())}&vanityurl={Uri.EscapeDataString(parsed.Value)}";
                var json = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("response", out var resp) &&
                    resp.TryGetProperty("success", out var succ) && succ.GetInt32() == 1 &&
                    resp.TryGetProperty("steamid", out var sid))
                {
                    var id = sid.GetString();
                    if (!string.IsNullOrWhiteSpace(id))
                        return id;
                }
            }
            catch
            {
                // Fallback to XML profile lookup below
            }
        }

        var xmlUrl = $"https://steamcommunity.com/id/{Uri.EscapeDataString(parsed.Value)}/?xml=1";
        var xml = await Http.GetStringAsync(xmlUrl, ct).ConfigureAwait(false);
        var resolved = SteamIdentityResolver.ExtractSteamId64FromProfileXml(xml);
        if (string.IsNullOrWhiteSpace(resolved))
            throw new SteamDataException(L.T("No se encontró ningún perfil de Steam con '{0}'. Prueba pegando la URL completa o tu SteamID64 de 17 dígitos.", parsed.Value));

        return resolved;
    }

    /// <summary>Public name and picture of an account, or null if Steam does not answer.</summary>
    public async Task<SteamAccount?> GetProfileAsync(string steamId64, CancellationToken ct = default) =>
        SteamIdentityResolver.ParseProfileXml(await TryGetStringAsync($"https://steamcommunity.com/profiles/{Uri.EscapeDataString(steamId64)}/?xml=1", ct).ConfigureAwait(false));

    public async Task<List<SteamGame>> GetUserGamesAsync(string steamId64, string? apiKey, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            try
            {
                var url = $"https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?key={Uri.EscapeDataString(apiKey.Trim())}&steamid={Uri.EscapeDataString(steamId64)}&include_appinfo=1&include_played_free_games=1";
                var json = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
                var games = SteamApiParser.ParseOwnedGamesJson(json);
                if (games.Count > 0)
                    return games;
            }
            catch
            {
                // Fallback to Community XML
            }
        }

        var xmlUrl = $"https://steamcommunity.com/profiles/{Uri.EscapeDataString(steamId64)}/games?tab=all&xml=1";
        var xml = await Http.GetStringAsync(xmlUrl, ct).ConfigureAwait(false);
        return SteamApiParser.ParseOwnedGamesXml(xml);
    }

    /// <summary>Names of the games that are in the store. Needs no API key. Games without an answer are left out.</summary>
    public async Task<Dictionary<int, string>> GetStoreNamesAsync(IEnumerable<int> appIds, CancellationToken ct = default, string? language = null)
    {
        var names = new Dictionary<int, string>();
        var lang = string.IsNullOrWhiteSpace(language) ? L.SteamLanguage : language;
        foreach (var chunk in appIds.Chunk(100)) // Keeps the URL short enough for Steam.
        {
            var request = JsonSerializer.Serialize(new
            {
                ids = chunk.Select(appid => new { appid }),
                context = new { language = lang, country_code = "US" },
                data_request = new { }
            });
            var json = await TryGetStringAsync($"https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json={Uri.EscapeDataString(request)}", ct).ConfigureAwait(false);
            foreach (var game in SteamApiParser.ParseStoreItemsJson(json))
                names[game.AppId] = game.Name;
        }

        return names;
    }

    /// <summary>
    /// Lists the DLCs with achievements for a game (no API key required).
    /// Queries SteamHunters' public achievement-groups endpoint first for exact per-DLC achievement lists,
    /// falling back to Steam Store <c>appdetails</c> when SteamHunters has no entry or is unreachable.
    /// Results are cached in memory per AppID for the current session.
    /// </summary>
    public async Task<IReadOnlyList<SteamDlcInfo>> GetGameDlcsAsync(int appId, CancellationToken ct = default)
    {
        if (appId <= 0)
            return [];
        if (_dlcCache.TryGetValue(appId, out var cached))
            return cached;

        var shJson = await TryGetStringAsync(
            $"https://steamhunters.com/api/GetAchievementGroups/v1?appid={appId}&includeMultiplayerGroup=false",
            ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(shJson) && shJson.Contains("\"groups\"", StringComparison.Ordinal))
        {
            var shDlcs = SteamApiParser.ParseSteamHuntersDlcGroupsJson(shJson);
            _dlcCache[appId] = shDlcs;
            return shDlcs;
        }

        var detailsJson = await TryGetStringAsync($"https://store.steampowered.com/api/appdetails?appids={appId}&l=english", ct).ConfigureAwait(false);
        var dlcIds = SteamApiParser.ParseAppDetailsDlcIds(detailsJson, appId);
        if (dlcIds.Count == 0)
        {
            // Only cache when Steam actually returned a valid JSON payload (not a transient network failure).
            if (!string.IsNullOrWhiteSpace(detailsJson))
                _dlcCache[appId] = [];
            return [];
        }

        var names = await GetStoreNamesAsync(dlcIds, ct, language: "english").ConfigureAwait(false);
        var dlcs = dlcIds
            .Select(id => new SteamDlcInfo(id, names.TryGetValue(id, out var name) ? name : $"DLC #{id}"))
            .ToList();
        _dlcCache[appId] = dlcs;
        return dlcs;
    }

    public async Task<List<SteamGame>> SearchSteamStoreGamesAsync(string query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            return new List<SteamGame>();

        var trimmed = query.Trim();
        var searchUrl = $"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(trimmed)}&l={L.SteamLanguage}&cc=US";
        var json = await Http.GetStringAsync(searchUrl, ct).ConfigureAwait(false);
        var hits = SteamApiParser.ParseStoreSearchJson(json);

        // A number can be an AppID or a name, such as "2048".
        if (int.TryParse(trimmed, out int appId) && appId > 0)
        {
            var detailsJson = await TryGetStringAsync($"https://store.steampowered.com/api/appdetails?appids={appId}&l={L.SteamLanguage}", ct).ConfigureAwait(false);
            var exactGame = detailsJson is null ? null : SteamApiParser.ParseAppDetailsGame(detailsJson, appId);
            if (exactGame is null && hits.Count == 0)
                exactGame = new SteamGame { AppId = appId, Name = L.T("Juego Steam #{0}", appId) };
            if (exactGame is not null)
            {
                hits.RemoveAll(g => g.AppId == appId);
                hits.Insert(0, exactGame);
            }
        }

        return hits;
    }

    public async Task<List<AchievementItem>> GetGameAchievementsAsync(
        string steamId64,
        int appId,
        string? apiKey,
        CancellationToken ct = default)
    {
        var globalPercentagesTask = GetGlobalPercentagesAsync(appId, ct);

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            try
            {
                var key = Uri.EscapeDataString(apiKey.Trim());
                var playerUrl = $"https://api.steampowered.com/ISteamUserStats/GetPlayerAchievements/v1/?key={key}&steamid={Uri.EscapeDataString(steamId64)}&appid={appId}&l={L.SteamLanguage}";
                var schemaEsUrl = $"https://api.steampowered.com/ISteamUserStats/GetSchemaForGame/v2/?key={key}&appid={appId}&l={L.SteamLanguage}";
                var schemaEnUrl = $"https://api.steampowered.com/ISteamUserStats/GetSchemaForGame/v2/?key={key}&appid={appId}&l=english";

                var playerTask = Http.GetStringAsync(playerUrl, ct);
                var schemaEsTask = TryGetStringAsync(schemaEsUrl, ct);
                var schemaEnTask = TryGetStringAsync(schemaEnUrl, ct);
                var userStatsUrl = $"https://api.steampowered.com/ISteamUserStats/GetUserStatsForGame/v2/?key={key}&steamid={Uri.EscapeDataString(steamId64)}&appid={appId}";
                var userStatsTask = TryGetStringAsync(userStatsUrl, ct);

                await Task.WhenAll(playerTask, schemaEsTask, schemaEnTask, globalPercentagesTask, userStatsTask).ConfigureAwait(false);

                var items = SteamApiParser.ParseAndMergeAchievementsFromWebApi(
                    await playerTask.ConfigureAwait(false),
                    await schemaEsTask.ConfigureAwait(false),
                    await schemaEnTask.ConfigureAwait(false),
                    await globalPercentagesTask.ConfigureAwait(false));

                var statsMap = SteamApiParser.ParseUserStatsJson(await userStatsTask.ConfigureAwait(false));
                SteamApiParser.ApplyStatProgressToAchievements(items, statsMap);
                return items;
            }
            catch (SteamDataException)
            {
                throw;
            }
            catch
            {
                // Fall back to Community XML if Web API request fails (e.g., invalid key or temporary HTTP 403/500)
            }
        }

        var xmlEsUrl = $"https://steamcommunity.com/profiles/{Uri.EscapeDataString(steamId64)}/stats/{appId}/?xml=1&l={L.SteamLanguage}";
        var xmlEnUrl = $"https://steamcommunity.com/profiles/{Uri.EscapeDataString(steamId64)}/stats/{appId}/?xml=1&l=english";

        var xmlEsTask = Http.GetStringAsync(xmlEsUrl, ct);
        var xmlEnTask = TryGetStringAsync(xmlEnUrl, ct);

        await Task.WhenAll(xmlEsTask, xmlEnTask, globalPercentagesTask).ConfigureAwait(false);

        return SteamApiParser.ParseAchievementsFromCommunityXml(
            await xmlEsTask.ConfigureAwait(false),
            await xmlEnTask.ConfigureAwait(false),
            await globalPercentagesTask.ConfigureAwait(false));
    }

    /// <summary>Share of players with each achievement. Empty if Steam does not answer.</summary>
    public async Task<IReadOnlyDictionary<string, double>> GetGlobalPercentagesAsync(int appId, CancellationToken ct)
    {
        try
        {
            var url = $"https://api.steampowered.com/ISteamUserStats/GetGlobalAchievementPercentagesForApp/v2/?gameid={appId}";
            var json = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
            return SteamApiParser.ParseGlobalPercentagesJson(json);
        }
        catch
        {
            return new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task<string?> TryGetStringAsync(string url, CancellationToken ct)
    {
        try
        {
            return await Http.GetStringAsync(url, ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }
}
