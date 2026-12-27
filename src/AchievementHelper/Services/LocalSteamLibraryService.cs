using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using AchievementHelper.Models;
using AchievementHelper.Services.Platform;

namespace AchievementHelper.Services;

/// <summary>
/// Detects the Steam accounts and installed games of this computer by reading loginusers.vdf,
/// libraryfolders.vdf and appmanifest_*.acf.
/// </summary>
public static partial class LocalSteamLibraryService
{
    [GeneratedRegex(@"""path""\s+""(?<path>[^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex LibraryPathRegex();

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

    /// <summary>Accounts that have signed in on this computer, the most recent first.</summary>
    public static List<SteamAccount> GetAccounts(ISteamLocator locator)
    {
        var accounts = new List<(SteamAccount Account, long LastLogin)>();
        foreach (var root in locator.FindSteamRoots())
        {
            try
            {
                var path = Path.Combine(root, "config", "loginusers.vdf");
                if (File.Exists(path))
                    accounts.AddRange(ParseLoginUsersVdf(File.ReadAllText(path)));
            }
            catch
            {
                // Detection is optional: the user can still type the profile.
            }
        }

        return accounts.OrderByDescending(a => a.LastLogin).Select(a => a.Account).DistinctBy(a => a.SteamId64).ToList();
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
