using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using AchievementHelper.Models;
using AchievementHelper.Services.Platform;

namespace AchievementHelper.Services;

/// <summary>
/// Reads what the Steam client keeps on this computer: accounts, played and installed games, and achievements.
/// It needs neither an API key nor a public profile.
/// </summary>
public static partial class LocalSteamLibraryService
{
    [GeneratedRegex(@"""path""\s+""(?<path>[^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex LibraryPathRegex();

    [GeneratedRegex(@"""installdir""\s+""(?<dir>[^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex InstallDirRegex();

    [GeneratedRegex(@"""appid""\s+""(?<id>\d+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AppIdRegex();

    [GeneratedRegex(@"""name""\s+""(?<name>[^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AppNameRegex();

    // Quoted text is matched as a whole, because a name can contain braces or escaped quotes.
    [GeneratedRegex(@"""(?<id>7656\d{13})""\s*\{(?<body>(?:""(?:[^""\\]|\\.)*""|[^""}])*)\}")]
    private static partial Regex AccountRegex();

    [GeneratedRegex(@"""(?<key>(?:[^""\\]|\\.)*)""\s*""(?<value>(?:[^""\\]|\\.)*)""")]
    private static partial Regex KeyValueRegex();

    [GeneratedRegex(@"\\(.)")]
    private static partial Regex EscapeRegex();

    [GeneratedRegex(@"""(?<text>(?:[^""\\]|\\.)*)""|[{}]")]
    private static partial Regex VdfTokenRegex();

    /// <summary>
    /// Accounts that have signed in on this computer, the most recent first.
    /// Reads <c>userdata/&lt;accountId&gt;/config/localconfig.vdf</c> instead of <c>config/loginusers.vdf</c>,
    /// because antivirus behavioral rules flag unsigned apps that open <c>loginusers.vdf</c> on startup.
    /// </summary>
    public static List<SteamAccount> GetAccounts(ISteamLocator locator)
    {
        var accounts = new List<(SteamAccount Account, DateTime LastWrite)>();
        foreach (var root in locator.FindSteamRoots())
        {
            var userdata = Path.Combine(root, "userdata");
            if (!Directory.Exists(userdata))
                continue;

            try
            {
                foreach (var dir in Directory.EnumerateDirectories(userdata))
                {
                    if (!uint.TryParse(Path.GetFileName(dir), NumberStyles.None, CultureInfo.InvariantCulture, out var id32) || id32 == 0)
                        continue;

                    var id64 = (76561197960265728UL + id32).ToString(CultureInfo.InvariantCulture);
                    var localConfigPath = Path.Combine(dir, "config", "localconfig.vdf");
                    string? name = null;
                    var lastWrite = Directory.GetLastWriteTimeUtc(dir);
                    if (File.Exists(localConfigPath))
                    {
                        lastWrite = File.GetLastWriteTimeUtc(localConfigPath);
                        name = ParsePersonaName(File.ReadAllText(localConfigPath));
                    }

                    accounts.Add((new SteamAccount(id64, !string.IsNullOrWhiteSpace(name) ? name : id64), lastWrite));
                }
            }
            catch
            {
                // Detection is optional: the user can still type the profile.
            }
        }

        return accounts.OrderByDescending(a => a.LastWrite).Select(a => a.Account).DistinctBy(a => a.SteamId64).ToList();
    }

    /// <summary>Reads the public <c>PersonaName</c> from a user's <c>localconfig.vdf</c>.</summary>
    public static string? ParsePersonaName(string vdfContent)
    {
        if (string.IsNullOrWhiteSpace(vdfContent))
            return null;

        foreach (Match pair in KeyValueRegex().Matches(vdfContent))
        {
            if (pair.Groups["key"].Value.Equals("PersonaName", StringComparison.OrdinalIgnoreCase))
            {
                var name = EscapeRegex().Replace(pair.Groups["value"].Value, "$1").Trim();
                if (name.Length > 0)
                    return name;
            }
        }

        return null;
    }

    /// <summary>Reads only the SteamID, the public name and the last login. The login name is ignored on purpose.</summary>
    public static List<(SteamAccount Account, long LastLogin)> ParseLoginUsersVdf(string vdfContent)
    {
        var accounts = new List<(SteamAccount, long)>();
        foreach (Match m in AccountRegex().Matches(vdfContent))
        {
            string name = string.Empty;
            long lastLogin = 0;
            foreach (Match pair in KeyValueRegex().Matches(m.Groups["body"].Value))
            {
                var value = pair.Groups["value"].Value;
                if (pair.Groups["key"].Value.Equals("PersonaName", StringComparison.OrdinalIgnoreCase))
                    name = EscapeRegex().Replace(value, "$1").Trim();
                else if (pair.Groups["key"].Value.Equals("Timestamp", StringComparison.OrdinalIgnoreCase))
                    _ = long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out lastLogin);
            }

            var id = m.Groups["id"].Value;
            accounts.Add((new SteamAccount(id, name.Length > 0 ? name : id), lastLogin));
        }

        return accounts;
    }

    /// <summary>
    /// Games the account has played, installed or has achievements for here. A game that is not installed has no name.
    /// Empty when the account has never signed in on this computer.
    /// </summary>
    public static List<SteamGame> GetPlayedGames(ISteamLocator locator, string steamId64)
    {
        var playtimes = new Dictionary<int, int>();
        foreach (var root in locator.FindSteamRoots())
        {
            try
            {
                var path = Path.Combine(root, "userdata", AccountId(steamId64), "config", "localconfig.vdf");
                if (!File.Exists(path))
                    continue;
                foreach (var (appId, minutes) in ParsePlaytimes(File.ReadAllText(path)))
                    playtimes[appId] = Math.Max(minutes, playtimes.GetValueOrDefault(appId));

                // Some games of the account have achievements here but no playtime.
                var stats = Path.Combine(root, "appcache", "stats");
                if (!Directory.Exists(stats))
                    continue;
                foreach (var file in Directory.EnumerateFiles(stats, $"UserGameStats_{AccountId(steamId64)}_*.bin"))
                {
                    if (int.TryParse(Path.GetFileNameWithoutExtension(file).Split('_')[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int appId))
                        playtimes.TryAdd(appId, 0);
                }
            }
            catch
            {
                // An unreadable file is the same as no file.
            }
        }

        if (playtimes.Count == 0)
            return new List<SteamGame>();

        var installed = GetInstalledAppIds(locator, out var names);
        foreach (var appId in installed)
            playtimes.TryAdd(appId, 0);
        return playtimes
            .Select(p => new SteamGame { AppId = p.Key, Name = names.GetValueOrDefault(p.Key, string.Empty), PlaytimeMinutes = p.Value })
            .ToList();
    }

    /// <summary>Reads the minutes played from Software/Valve/Steam/apps/{appId}/Playtime.</summary>
    public static Dictionary<int, int> ParsePlaytimes(string localConfigVdf)
    {
        var playtimes = new Dictionary<int, int>();
        var path = new List<string>();
        string? key = null;
        foreach (Match token in VdfTokenRegex().Matches(localConfigVdf))
        {
            if (token.Value == "{")
            {
                path.Add(key ?? string.Empty);
                key = null;
            }
            else if (token.Value == "}")
            {
                if (path.Count > 0)
                    path.RemoveAt(path.Count - 1);
                key = null;
            }
            else if (key is null)
            {
                key = token.Groups["text"].Value;
            }
            else
            {
                if (path is [.., var steam, var apps, var id] &&
                    key.Equals("Playtime", StringComparison.OrdinalIgnoreCase) &&
                    apps.Equals("apps", StringComparison.OrdinalIgnoreCase) &&
                    steam.Equals("Steam", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int appId) && appId > 0 &&
                    int.TryParse(token.Groups["text"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int minutes))
                    playtimes[appId] = minutes;
                key = null;
            }
        }

        return playtimes;
    }

    /// <summary>
    /// Reads AppIDs (games and owned DLCs) from Steam's local <c>apptickets</c> section in <c>localconfig.vdf</c>.
    /// When the base game's AppID is present here, Steam has cached ownership tickets for the game and every DLC the account owns.
    /// </summary>
    public static HashSet<int> GetOwnedAppTicketIds(ISteamLocator locator, string steamId64)
    {
        var owned = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(steamId64))
            return owned;

        string accountId;
        try
        {
            accountId = AccountId(steamId64);
        }
        catch
        {
            return owned;
        }

        foreach (var root in locator.FindSteamRoots())
        {
            try
            {
                var path = Path.Combine(root, "userdata", accountId, "config", "localconfig.vdf");
                if (!File.Exists(path))
                    continue;
                foreach (var appId in ParseAppTicketIds(File.ReadAllText(path)))
                    owned.Add(appId);
            }
            catch
            {
                // Ownership detection is optional: unreadable files leave ownership unknown.
            }
        }

        return owned;
    }

    /// <summary>Extracts every numeric AppID listed under the <c>apptickets</c> block of <c>localconfig.vdf</c>.</summary>
    public static HashSet<int> ParseAppTicketIds(string localConfigVdf)
    {
        var appIds = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(localConfigVdf))
            return appIds;

        var path = new List<string>();
        string? key = null;
        foreach (Match token in VdfTokenRegex().Matches(localConfigVdf))
        {
            if (token.Value == "{")
            {
                path.Add(key ?? string.Empty);
                key = null;
            }
            else if (token.Value == "}")
            {
                if (path.Count > 0)
                    path.RemoveAt(path.Count - 1);
                key = null;
            }
            else if (key is null)
            {
                key = token.Groups["text"].Value;
            }
            else
            {
                if (path is [.., var section] &&
                    section.Equals("apptickets", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int appId) &&
                    appId > 0)
                {
                    appIds.Add(appId);
                }
                key = null;
            }
        }

        return appIds;
    }

    /// <summary>Achievements of a game as the Steam client last saw them. Empty if it has no data for that account and game.</summary>
    public static List<AchievementItem> GetAchievements(ISteamLocator locator, string steamId64, int appId)
    {
        foreach (var root in locator.FindSteamRoots())
        {
            try
            {
                var folder = Path.Combine(root, "appcache", "stats");
                var schema = Path.Combine(folder, $"UserGameStatsSchema_{appId}.bin");
                var userStats = Path.Combine(folder, $"UserGameStats_{AccountId(steamId64)}_{appId}.bin");
                if (!File.Exists(schema) || !File.Exists(userStats))
                    continue;
                var items = SteamStatsFileParser.ParseAchievements(File.ReadAllBytes(schema), File.ReadAllBytes(userStats), appId);
                if (items.Count > 0)
                    return items;
            }
            catch
            {
                // Undocumented files: if they cannot be read, the caller keeps Steam's own error.
            }
        }

        return new List<AchievementItem>();
    }

    /// <summary>Steam names its local folders with the lower 32 bits of the SteamID64.</summary>
    private static string AccountId(string steamId64) =>
        ((uint)ulong.Parse(steamId64, NumberStyles.None, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture);

    public static HashSet<int> GetInstalledAppIds(ISteamLocator locator, out Dictionary<int, string> installedNames)
    {
        installedNames = new Dictionary<int, string>();
        var installedIds = new HashSet<int>();

        foreach (var libraryRoot in DiscoverSteamLibraryPaths(locator))
        {
            var steamapps = Path.Combine(libraryRoot, "steamapps");
            if (!Directory.Exists(steamapps))
                continue;

            try
            {
                foreach (var acf in Directory.EnumerateFiles(steamapps, "appmanifest_*.acf"))
                {
                    var content = File.ReadAllText(acf);
                    var parsed = ParseAppManifestAcf(content);
                    if (parsed is { AppId: > 0 } info)
                    {
                        installedIds.Add(info.AppId);
                        if (!string.IsNullOrWhiteSpace(info.Name))
                            installedNames[info.AppId] = info.Name;
                    }
                }
            }
            catch
            {
                // Ignore unreadable folders
            }
        }

        return installedIds;
    }

    public static List<string> ParseLibraryFoldersVdf(string vdfContent, StringComparer? pathComparer = null)
    {
        var paths = new List<string>();
        if (string.IsNullOrWhiteSpace(vdfContent))
            return paths;

        foreach (Match m in LibraryPathRegex().Matches(vdfContent))
        {
            var raw = m.Groups["path"].Value.Replace(@"\\", @"\").Trim();
            if (!string.IsNullOrWhiteSpace(raw) && !paths.Contains(raw, pathComparer ?? StringComparer.OrdinalIgnoreCase))
                paths.Add(raw);
        }

        return paths;
    }

    /// <summary>The folder name under steamapps/common where Steam installed the game.</summary>
    public static string? ParseInstallDir(string acfContent)
    {
        if (string.IsNullOrWhiteSpace(acfContent))
            return null;
        var match = InstallDirRegex().Match(acfContent);
        var dir = match.Success ? match.Groups["dir"].Value.Trim() : string.Empty;
        return dir.Length == 0 ? null : dir;
    }

    /// <summary>Folder of each installed game, to tell which game a running program belongs to.</summary>
    public static List<(int AppId, string FolderPath)> GetInstalledGameFolders(ISteamLocator locator)
    {
        var folders = new List<(int AppId, string FolderPath)>();
        foreach (var libraryRoot in DiscoverSteamLibraryPaths(locator))
        {
            var steamapps = Path.Combine(libraryRoot, "steamapps");
            if (!Directory.Exists(steamapps))
                continue;

            try
            {
                foreach (var acf in Directory.EnumerateFiles(steamapps, "appmanifest_*.acf"))
                {
                    var content = File.ReadAllText(acf);
                    if (ParseAppManifestAcf(content) is { AppId: > 0 } info && ParseInstallDir(content) is { } installDir)
                        folders.Add((info.AppId, Path.Combine(steamapps, "common", installDir)));
                }
            }
            catch
            {
                // Ignore unreadable folders
            }
        }

        return folders;
    }

    public static (int AppId, string Name)? ParseAppManifestAcf(string acfContent)
    {
        if (string.IsNullOrWhiteSpace(acfContent))
            return null;

        var idMatch = AppIdRegex().Match(acfContent);
        if (!idMatch.Success || !int.TryParse(idMatch.Groups["id"].Value, out int appId))
            return null;

        var nameMatch = AppNameRegex().Match(acfContent);
        var name = nameMatch.Success ? nameMatch.Groups["name"].Value.Trim() : string.Empty;
        return (appId, name);
    }

    private static List<string> DiscoverSteamLibraryPaths(ISteamLocator locator)
    {
        var roots = new List<string>(locator.FindSteamRoots());
        foreach (var steamPath in roots.ToArray())
        {
            var vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdfPath))
                continue;

            try
            {
                var content = File.ReadAllText(vdfPath);
                foreach (var lib in ParseLibraryFoldersVdf(content, locator.PathComparer))
                {
                    if (!roots.Contains(lib, locator.PathComparer))
                        roots.Add(lib);
                }
            }
            catch
            {
                // Ignore unreadable VDF
            }
        }

        return roots;
    }
}
