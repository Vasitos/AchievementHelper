namespace AchievementHelper.Services.Platform;

/// <summary>
/// Finds Steam installed from a distribution package, Flatpak or Snap.
/// </summary>
public sealed class LinuxSteamLocator(string home, string dataHome) : ISteamLocator
{
    public StringComparer PathComparer => StringComparer.Ordinal;

    public IReadOnlyList<string> FindSteamRoots()
    {
        string[] candidates =
        [
            Path.Combine(dataHome, "Steam"),
            Path.Combine(home, ".local", "share", "Steam"),
            Path.Combine(home, ".steam", "steam"),
            Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
            Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam")
        ];

        return candidates
            .Where(path => Directory.Exists(Path.Combine(path, "steamapps")))
            .Select(ResolveLink) // ~/.steam/steam is usually a link to another candidate
            .Distinct(PathComparer)
            .ToList();
    }

    private static string ResolveLink(string path)
    {
        try
        {
            return Directory.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;
        }
        catch (IOException)
        {
            return path;
        }
    }
}
