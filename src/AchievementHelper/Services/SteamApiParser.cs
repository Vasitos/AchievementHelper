using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AchievementHelper.Localization;
using AchievementHelper.Models;

namespace AchievementHelper.Services;

/// <summary>
/// Exception thrown when Steam returns an explicit privacy, configuration, or game-stats error.
/// </summary>
public sealed class SteamDataException : Exception
{
    public SteamDataException(string message) : base(message) { }
}

/// <summary>
/// Pure JSON and XML parsers for Steam Web API and Steam Community endpoints.
/// </summary>
public static class SteamApiParser
{
    private sealed record SchemaAchievementInfo(
        string DisplayName,
        string Description,
        bool Hidden,
        string Icon,
        string IconGray);

    public static List<SteamGame> ParseOwnedGamesJson(string json)
    {
        var result = new List<SteamGame>();
        if (string.IsNullOrWhiteSpace(json))
            return result;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("response", out var response))
            return result;

        if (!response.TryGetProperty("games", out var gamesEl) || gamesEl.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var g in gamesEl.EnumerateArray())
        {
            if (!g.TryGetProperty("appid", out var appIdEl) || !appIdEl.TryGetInt32(out int appId))
                continue;

            var name = g.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? $"App {appId}" : $"App {appId}";
            int playtime = g.TryGetProperty("playtime_forever", out var ptEl) && ptEl.TryGetInt32(out int p) ? p : 0;

            result.Add(new SteamGame
            {
                AppId = appId,
                Name = name,
                PlaytimeMinutes = playtime
            });
        }

        return result
            .OrderByDescending(g => g.PlaytimeMinutes)
            .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static List<SteamGame> ParseOwnedGamesXml(string xml)
    {
        var result = new List<SteamGame>();
        if (string.IsNullOrWhiteSpace(xml))
            return result;

        try
        {
            var doc = ParseXmlSanitized(xml);
            var error = doc.Root?.Element("error")?.Value;
            if (!string.IsNullOrWhiteSpace(error))
                throw new SteamDataException(L.T("Steam devolvió un error al leer tu biblioteca: {0}", error));

            var games = doc.Root?.Element("games")?.Elements("game");
            if (games is null)
                return result;

            foreach (var g in games)
            {
                if (!int.TryParse(g.Element("appID")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int appId))
                    continue;

                var name = g.Element("name")?.Value?.Trim();
                if (string.IsNullOrWhiteSpace(name))
                    name = $"App {appId}";

                int minutes = 0;
                var hoursStr = g.Element("hoursOnRecord")?.Value?.Replace(",", string.Empty).Trim();
                if (double.TryParse(hoursStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double hours))
                    minutes = (int)Math.Round(hours * 60.0);

                result.Add(new SteamGame
                {
                    AppId = appId,
                    Name = name,
                    PlaytimeMinutes = minutes
                });
            }
        }
        catch (SteamDataException)
        {
            throw;
        }
        catch
        {
            // Fallback regex extraction if Steam returns malformed XML outside CDATA
            foreach (Match m in Regex.Matches(xml, @"<game>(?<body>.*?)</game>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                var body = m.Groups["body"].Value;
                var idMatch = Regex.Match(body, @"<appID>\s*(\d+)\s*</appID>", RegexOptions.IgnoreCase);
                if (!idMatch.Success || !int.TryParse(idMatch.Groups[1].Value, out int appId))
                    continue;

                var nameMatch = Regex.Match(body, @"<name>\s*(?:<!\[CDATA\[(?<cdata>.*?)\]\]>|(?<plain>.*?))\s*</name>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                var name = nameMatch.Success
                    ? System.Net.WebUtility.HtmlDecode((nameMatch.Groups["cdata"].Success ? nameMatch.Groups["cdata"].Value : nameMatch.Groups["plain"].Value).Trim())
                    : $"App {appId}";
                if (string.IsNullOrWhiteSpace(name))
                    name = $"App {appId}";

                int minutes = 0;
                var hrsMatch = Regex.Match(body, @"<hoursOnRecord>\s*([^<]+)\s*</hoursOnRecord>", RegexOptions.IgnoreCase);
                if (hrsMatch.Success)
                {
                    var hoursStr = hrsMatch.Groups[1].Value.Replace(",", string.Empty).Trim();
                    if (double.TryParse(hoursStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double hours))
                        minutes = (int)Math.Round(hours * 60.0);
                }

                result.Add(new SteamGame
                {
                    AppId = appId,
                    Name = name,
                    PlaytimeMinutes = minutes
                });
            }
        }

        return result
            .OrderByDescending(g => g.PlaytimeMinutes)
            .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static List<SteamGame> ParseStoreSearchJson(string json)
    {
        var result = new List<SteamGame>();
        if (string.IsNullOrWhiteSpace(json))
            return result;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out var idEl) || !idEl.TryGetInt32(out int appId))
                continue;

            var name = item.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(name))
                continue;

            result.Add(new SteamGame
            {
                AppId = appId,
                Name = name
            });
        }

        return result;
    }

    /// <summary>Address of each picture of the first game, by its usual file name.</summary>
    public static Dictionary<string, string> ParseStoreArtworkJson(string json)
    {
        var result = new Dictionary<string, string>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var assets = doc.RootElement.GetProperty("response").GetProperty("store_items")[0].GetProperty("assets");
            var format = assets.GetProperty("asset_url_format").GetString() ?? string.Empty;
            foreach (var (file, asset) in new[] { ("header.jpg", "header"), ("library_600x900.jpg", "library_capsule"), ("library_hero.jpg", "library_hero") })
            {
                if (assets.TryGetProperty(asset, out var el) && el.GetString() is { Length: > 0 } path)
                    result[file] = "https://shared.akamai.steamstatic.com/store_item_assets/" + format.Replace("${FILENAME}", path);
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            // Removed games have no pictures: the placeholder stays.
        }

        return result;
    }

    public static List<SteamGame> ParseStoreItemsJson(string? json)
    {
        var result = new List<SteamGame>();
        if (string.IsNullOrWhiteSpace(json))
            return result;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("response", out var response) ||
                !response.TryGetProperty("store_items", out var items) || items.ValueKind != JsonValueKind.Array)
                return result;

            foreach (var item in items.EnumerateArray())
            {
                // Steam answers success 15 and an empty name for tools and removed games.
                if (item.TryGetProperty("appid", out var idEl) && idEl.TryGetInt32(out int appId) && appId > 0 &&
                    item.TryGetProperty("name", out var nameEl) && nameEl.GetString() is { } name && !string.IsNullOrWhiteSpace(name))
                    result.Add(new SteamGame { AppId = appId, Name = name.Trim() });
            }
        }
        catch (JsonException)
        {
            // Names are optional: installed games keep the one in their manifest.
        }

        return result;
    }

    public static SteamGame? ParseAppDetailsGame(string json, int appId)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty(appId.ToString(CultureInfo.InvariantCulture), out var appNode))
            return null;

        if (!appNode.TryGetProperty("success", out var successEl) || !successEl.GetBoolean())
            return null;

        if (!appNode.TryGetProperty("data", out var dataEl))
            return null;

        var name = dataEl.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
        return string.IsNullOrWhiteSpace(name) ? null : new SteamGame { AppId = appId, Name = name };
    }

    /// <summary>Extracts the list of DLC AppIDs from Steam Store's <c>appdetails</c> JSON response.</summary>
    public static List<int> ParseAppDetailsDlcIds(string? json, int appId)
    {
        var result = new List<int>();
        if (string.IsNullOrWhiteSpace(json))
            return result;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty(appId.ToString(CultureInfo.InvariantCulture), out var appNode))
                return result;
            if (!appNode.TryGetProperty("success", out var successEl) || !successEl.GetBoolean())
                return result;
            if (!appNode.TryGetProperty("data", out var dataEl))
                return result;
            if (!dataEl.TryGetProperty("dlc", out var dlcEl) || dlcEl.ValueKind != JsonValueKind.Array)
                return result;

            var seen = new HashSet<int>();
            foreach (var item in dlcEl.EnumerateArray())
            {
                if (item.TryGetInt32(out int dlcId) && dlcId > 0 && seen.Add(dlcId))
                    result.Add(dlcId);
            }
        }
        catch (JsonException)
        {
            // DLC metadata is optional.
        }

        return result;
    }

    /// <summary>
    /// Parses SteamHunters <c>GetAchievementGroups/v1</c> JSON into per-DLC achievement groups.
    /// Free content updates without a positive <c>dlcAppId</c> are excluded so only paid/store DLCs are returned.
    /// </summary>
    public static List<SteamDlcInfo> ParseSteamHuntersDlcGroupsJson(string? json)
    {
        var result = new List<SteamDlcInfo>();
        if (string.IsNullOrWhiteSpace(json))
            return result;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("groups", out var groupsEl) || groupsEl.ValueKind != JsonValueKind.Array)
                return result;

            foreach (var group in groupsEl.EnumerateArray())
            {
                if (!group.TryGetProperty("dlcAppId", out var idEl) || !idEl.TryGetInt32(out int dlcAppId) || dlcAppId <= 0)
                    continue;

                var name = group.TryGetProperty("dlcAppName", out var dlcNameEl) ? dlcNameEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(name) && group.TryGetProperty("name", out var nameEl))
                    name = nameEl.GetString();
                name = string.IsNullOrWhiteSpace(name) ? $"DLC #{dlcAppId}" : name.Trim();

                var apiNames = new List<string>();
                if (group.TryGetProperty("achievementApiNames", out var apiEl) && apiEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in apiEl.EnumerateArray())
                    {
                        var api = item.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(api))
                            apiNames.Add(api);
                    }
                }

                if (apiNames.Count > 0)
                    result.Add(new SteamDlcInfo(dlcAppId, name, IsOwned: null, AchievementApiNames: apiNames));
            }
        }
        catch (JsonException)
        {
            // SteamHunters metadata is optional; caller falls back to Steam Store appdetails.
        }

        return result;
    }

    public static Dictionary<string, double> ParseGlobalPercentagesJson(string json)
    {
        var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
            return map;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("achievementpercentages", out var root))
            return map;

        if (!root.TryGetProperty("achievements", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return map;

        foreach (var item in arr.EnumerateArray())
        {
            var name = item.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(name) || !item.TryGetProperty("percent", out var pEl))
                continue;

            double percent;
            if (pEl.ValueKind == JsonValueKind.Number && pEl.TryGetDouble(out percent))
            {
                map[name] = percent;
            }
            else if (pEl.ValueKind == JsonValueKind.String &&
                     double.TryParse(pEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out percent))
            {
                map[name] = percent;
            }
        }

        return map;
    }

    public static Dictionary<string, double> ParseUserStatsJson(string? json)
    {
        var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
            return map;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("playerstats", out var ps))
                return map;
            if (!ps.TryGetProperty("stats", out var stats) || stats.ValueKind != JsonValueKind.Array)
                return map;

            foreach (var s in stats.EnumerateArray())
            {
                var name = s.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(name) || !s.TryGetProperty("value", out var vEl))
                    continue;
                if (vEl.TryGetDouble(out double val))
                    map[name] = val;
            }
        }
        catch
        {
            // Stats are optional enrichment
        }

        return map;
    }

    public static void ApplyStatProgressToAchievements(
        IList<AchievementItem> items,
        IReadOnlyDictionary<string, double> userStats)
    {
        if (items.Count == 0 || userStats.Count == 0)
            return;

        foreach (var item in items)
        {
            if (item.IsUnlocked)
                continue;

            // Match stat by exact ApiName or stripped ACH_ prefix
            double? statVal = null;
            if (userStats.TryGetValue(item.ApiName, out double v1))
                statVal = v1;
            else if (item.ApiName.StartsWith("ACH_", StringComparison.OrdinalIgnoreCase) &&
                     userStats.TryGetValue(item.ApiName[4..], out double v2))
                statVal = v2;

            if (!statVal.HasValue)
                continue;

            // Infer target number from description (e.g. "100 enemies", "50 veces", "10.000 pasos", "10,000 steps")
            var m = Regex.Match(item.Description ?? string.Empty, @"\b(?:\d{1,3}(?:[.,\s]\d{3})+|\d{1,6})\b");
            if (m.Success && double.TryParse(Regex.Replace(m.Value, @"\D", string.Empty), NumberStyles.None, CultureInfo.InvariantCulture, out double target) && target > 1)
            {
                item.ProgressCurrent = Math.Min(statVal.Value, target);
                item.ProgressMax = target;
            }
        }
    }

    public static List<AchievementItem> ParseAndMergeAchievementsFromWebApi(
        string playerAchievementsJson,
        string? schemaEsJson,
        string? schemaEnJson,
        IReadOnlyDictionary<string, double>? globalPercentages = null)
    {
        using var playerDoc = JsonDocument.Parse(playerAchievementsJson);
        if (!playerDoc.RootElement.TryGetProperty("playerstats", out var statsEl))
            throw new SteamDataException(L.T("Respuesta inesperada de Steam al consultar los logros."));

        if (statsEl.TryGetProperty("success", out var successEl) && !successEl.GetBoolean())
        {
            var err = statsEl.TryGetProperty("error", out var errEl) ? errEl.GetString() : L.T("Error desconocido");
            throw new SteamDataException(MapSteamApiError(err));
        }

        if (!statsEl.TryGetProperty("achievements", out var achievementsEl) || achievementsEl.ValueKind != JsonValueKind.Array)
            throw new SteamDataException(L.T("Este juego no tiene logros registrados en Steam o no hay datos disponibles."));

        var schemaEs = ParseSchemaAchievements(schemaEsJson);
        var schemaEn = ParseSchemaAchievements(schemaEnJson);

        var items = new List<AchievementItem>();
        foreach (var a in achievementsEl.EnumerateArray())
        {
            var apiName = a.TryGetProperty("apiname", out var apiEl) ? apiEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(apiName))
                continue;

            bool achieved = a.TryGetProperty("achieved", out var achEl) && achEl.TryGetInt32(out int achVal) && achVal == 1;
            long unlockUnix = a.TryGetProperty("unlocktime", out var utEl) && utEl.TryGetInt64(out long ut) ? ut : 0;
            DateTimeOffset? unlockTime = achieved && unlockUnix > 0
                ? DateTimeOffset.FromUnixTimeSeconds(unlockUnix)
                : null;

            var playerName = a.TryGetProperty("name", out var pnEl) ? pnEl.GetString() : null;
            var playerDesc = a.TryGetProperty("description", out var pdEl) ? pdEl.GetString() : null;

            schemaEs.TryGetValue(apiName, out var es);
            schemaEn.TryGetValue(apiName, out var en);

            string displayName = FirstNonEmpty(es?.DisplayName, playerName, en?.DisplayName, apiName);
            string displayNameEn = FirstNonEmpty(en?.DisplayName, displayName);
            string description = FirstNonEmpty(es?.Description, playerDesc, en?.Description);
            bool hidden = es?.Hidden ?? en?.Hidden ?? false;

            double? globalPct = null;
            if (globalPercentages is not null && globalPercentages.TryGetValue(apiName, out double pct))
                globalPct = pct;

            items.Add(new AchievementItem
            {
                ApiName = apiName,
                DisplayName = displayName,
                DisplayNameEnglish = displayNameEn,
                Description = description,
                IsHidden = hidden,
                IsUnlocked = achieved,
                UnlockTime = unlockTime,
                GlobalUnlockPercent = globalPct,
                IconUrl = es?.Icon ?? en?.Icon ?? string.Empty,
                IconGrayUrl = es?.IconGray ?? en?.IconGray ?? string.Empty
            });
        }

        return items;
    }

    public static List<AchievementItem> ParseAchievementsFromCommunityXml(
        string statsXmlEs,
        string? statsXmlEn = null,
        IReadOnlyDictionary<string, double>? globalPercentages = null)
    {
        if (string.IsNullOrWhiteSpace(statsXmlEs))
            throw new SteamDataException(L.T("Steam devolvió una respuesta vacía al consultar las estadísticas."));

        if (statsXmlEs.Contains("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) ||
            statsXmlEs.Contains("<html", StringComparison.OrdinalIgnoreCase) ||
            !statsXmlEs.Contains("<playerstats", StringComparison.OrdinalIgnoreCase))
        {
            throw new SteamDataException(L.T("Steam no entregó los logros de este juego. Algunos juegos solo los dan con una Steam Web API Key."));
        }

        XDocument docEs;
        try
        {
            docEs = ParseXmlSanitized(statsXmlEs);
        }
        catch (System.Xml.XmlException)
        {
            throw new SteamDataException(L.T("Este juego no tiene logros disponibles en Steam o devolvió un formato no válido."));
        }

        var root = docEs.Root;
        if (root is null)
            throw new SteamDataException(L.T("No se pudo leer el XML de logros de Steam."));

        var error = root.Element("error")?.Value?.Trim();
        if (!string.IsNullOrWhiteSpace(error))
            throw new SteamDataException(MapSteamApiError(error));

        var privacy = root.Element("privacyState")?.Value?.Trim();
        if (!string.IsNullOrWhiteSpace(privacy) && !privacy.Equals("public", StringComparison.OrdinalIgnoreCase))
            throw new SteamDataException(L.T("Tu perfil o detalles de juego en Steam son privados. Configúralos como Públicos en Privacidad de Steam o usa una Steam Web API Key."));

        var enLookup = new Dictionary<string, (string Name, string Description)>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(statsXmlEn))
        {
            try
            {
                var docEn = ParseXmlSanitized(statsXmlEn);
                var achEnNodes = docEn.Root?.Element("achievements")?.Elements("achievement");
                if (achEnNodes is not null)
                {
                    foreach (var node in achEnNodes)
                    {
                        var api = node.Element("apiname")?.Value?.Trim();
                        if (string.IsNullOrWhiteSpace(api)) continue;
                        enLookup[api] = (
                            node.Element("name")?.Value?.Trim() ?? string.Empty,
                            node.Element("description")?.Value?.Trim() ?? string.Empty);
                    }
                }
            }
            catch
            {
                // English XML is optional enrichment; ignore parse errors.
            }
        }

        var achNodes = root.Element("achievements")?.Elements("achievement").ToList() ?? new List<XElement>();
        if (achNodes.Count == 0)
            throw new SteamDataException(L.T("Este juego no tiene logros o el perfil no permite ver estadísticas de este juego."));

        var items = new List<AchievementItem>();
        foreach (var node in achNodes)
        {
            var apiName = node.Element("apiname")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(apiName))
                continue;

            bool unlocked = node.Attribute("closed")?.Value == "1";
            long unlockUnix = long.TryParse(node.Element("unlockTimestamp")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long ts) ? ts : 0;
            DateTimeOffset? unlockTime = unlocked && unlockUnix > 0
                ? DateTimeOffset.FromUnixTimeSeconds(unlockUnix)
                : null;

            var nameEs = node.Element("name")?.Value?.Trim() ?? string.Empty;
            var descEs = node.Element("description")?.Value?.Trim() ?? string.Empty;
            var iconOpen = node.Element("iconClosed")?.Value?.Trim() ?? string.Empty;
            var iconLocked = node.Element("iconOpen")?.Value?.Trim() ?? string.Empty;

            enLookup.TryGetValue(apiName, out var enInfo);
            var displayName = FirstNonEmpty(nameEs, enInfo.Name, apiName);
            var displayNameEn = FirstNonEmpty(enInfo.Name, displayName);
            var description = FirstNonEmpty(descEs, enInfo.Description);
            bool isHidden = string.IsNullOrWhiteSpace(description) && !unlocked;

            double? globalPct = null;
            if (globalPercentages is not null && globalPercentages.TryGetValue(apiName, out double pct))
                globalPct = pct;

            items.Add(new AchievementItem
            {
                ApiName = apiName,
                DisplayName = displayName,
                DisplayNameEnglish = displayNameEn,
                Description = description,
                IsHidden = isHidden,
                IsUnlocked = unlocked,
                UnlockTime = unlockTime,
                GlobalUnlockPercent = globalPct,
                IconUrl = iconOpen,
                IconGrayUrl = iconLocked
            });
        }

        return items;
    }

    private static Dictionary<string, SchemaAchievementInfo> ParseSchemaAchievements(string? schemaJson)
    {
        var map = new Dictionary<string, SchemaAchievementInfo>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(schemaJson))
            return map;

        try
        {
            using var doc = JsonDocument.Parse(schemaJson);
            if (!doc.RootElement.TryGetProperty("game", out var gameEl))
                return map;
            if (!gameEl.TryGetProperty("availableGameStats", out var statsEl))
                return map;
            if (!statsEl.TryGetProperty("achievements", out var achArray) || achArray.ValueKind != JsonValueKind.Array)
                return map;

            foreach (var a in achArray.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var displayName = a.TryGetProperty("displayName", out var dEl) ? dEl.GetString() ?? string.Empty : string.Empty;
                var description = a.TryGetProperty("description", out var descEl) ? descEl.GetString() ?? string.Empty : string.Empty;
                bool hidden = a.TryGetProperty("hidden", out var hEl) && hEl.TryGetInt32(out int hv) && hv == 1;
                var icon = a.TryGetProperty("icon", out var iEl) ? iEl.GetString() ?? string.Empty : string.Empty;
                var iconGray = a.TryGetProperty("icongray", out var igEl) ? igEl.GetString() ?? string.Empty : string.Empty;

                map[name] = new SchemaAchievementInfo(displayName, description, hidden, icon, iconGray);
            }
        }
        catch
        {
            // Schema enrichment is best-effort.
        }

        return map;
    }

    private static string MapSteamApiError(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return L.T("Error al consultar los logros en Steam.");

        if (raw.Contains("not public", StringComparison.OrdinalIgnoreCase) ||
            raw.Contains("private", StringComparison.OrdinalIgnoreCase))
        {
            return L.T("El perfil o los 'Detalles de juegos' de Steam están en privado. En Steam -> Editar perfil -> Configuración de privacidad, pon 'Detalles de los juegos' en Público.");
        }

        if (raw.Contains("no stats", StringComparison.OrdinalIgnoreCase))
        {
            return L.T("Este juego no tiene logros o estadísticas disponibles en Steam.");
        }

        return L.T("Steam informó: {0}", raw);
    }

    public static XDocument ParseXmlSanitized(string xml)
    {
        // Strip invalid XML 1.0 control chars, escape bare '&', and escape bare '<' not starting a tag/comment/CDATA.
        // CDATA sections are matched first and kept as they are, because escapes inside them would be shown.
        var noCtrl = Regex.Replace(xml, @"[\x00-\x08\x0B\x0C\x0E-\x1F]", string.Empty);
        var sanitized = Regex.Replace(
            noCtrl,
            @"<!\[CDATA\[.*?\]\]>|&(?!amp;|lt;|gt;|quot;|apos;|#\d+;|#x[0-9a-fA-F]+;)|<(?!/?[A-Za-z_:]|!\[CDATA\[|!--|\?)",
            m => m.Value switch { "&" => "&amp;", "<" => "&lt;", _ => m.Value },
            RegexOptions.Singleline);
        return XDocument.Parse(sanitized);
    }

    private static string FirstNonEmpty(params string?[] candidates)
    {
        foreach (var c in candidates)
        {
            if (!string.IsNullOrWhiteSpace(c))
                return c.Trim();
        }
        return string.Empty;
    }
}
