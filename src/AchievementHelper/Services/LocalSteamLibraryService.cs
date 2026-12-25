using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AchievementHelper.Services;

/// <summary>
/// Detects Steam games installed locally on the user's PC by reading libraryfolders.vdf and appmanifest_*.acf.
/// </summary>
public static partial class LocalSteamLibraryService
{
    [GeneratedRegex(@"""path""\s+""(?<path>[^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex LibraryPathRegex();

    [GeneratedRegex(@"""appid""\s+""(?<id>\d+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AppIdRegex();

    [GeneratedRegex(@"""name""\s+""(?<name>[^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AppNameRegex();

    public static HashSet<int> GetInstalledAppIds(out Dictionary<int, string> installedNames)
    {
        installedNames = new Dictionary<int, string>();
        var installedIds = new HashSet<int>();

        foreach (var libraryRoot in DiscoverSteamLibraryPaths())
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

    public static List<string> ParseLibraryFoldersVdf(string vdfContent)
    {
        var paths = new List<string>();
        if (string.IsNullOrWhiteSpace(vdfContent))
            return paths;

        foreach (Match m in LibraryPathRegex().Matches(vdfContent))
        {
            var raw = m.Groups["path"].Value.Replace(@"\\", @"\").Trim();
            if (!string.IsNullOrWhiteSpace(raw) && !paths.Contains(raw, StringComparer.OrdinalIgnoreCase))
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

    private static List<string> DiscoverSteamLibraryPaths()
    {
        var roots = new List<string>();
        var steamPath = FindSteamInstallPath();
        if (string.IsNullOrWhiteSpace(steamPath))
            return roots;

        roots.Add(steamPath);
        var vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdfPath))
        {
            try
            {
                var content = File.ReadAllText(vdfPath);
                foreach (var lib in ParseLibraryFoldersVdf(content))
                {
                    if (!roots.Contains(lib, StringComparer.OrdinalIgnoreCase))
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

    private static string? FindSteamInstallPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var val = key?.GetValue("SteamPath") as string;
            if (!string.IsNullOrWhiteSpace(val) && Directory.Exists(val))
                return val.Replace('/', '\\');
        }
        catch
        {
            // Ignore registry access issues
        }

        var defaultPath = @"C:\Program Files (x86)\Steam";
        return Directory.Exists(defaultPath) ? defaultPath : null;
    }
}
