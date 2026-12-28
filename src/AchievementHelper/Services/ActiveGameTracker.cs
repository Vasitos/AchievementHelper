namespace AchievementHelper.Services;

/// <summary>
/// Tells which installed Steam game is being played: the one whose folder holds the program in front.
/// It does not touch the disk or the processes; the caller gives it the path of the foreground program.
/// </summary>
public sealed class ActiveGameTracker
{
    private readonly List<(int AppId, string Folder)> _folders;
    private readonly StringComparison _comparison;

    public ActiveGameTracker(IReadOnlyList<(int AppId, string FolderPath)> installed, StringComparison comparison)
    {
        _comparison = comparison;
        _folders = installed
            .Select(g => (g.AppId, Folder: Normalize(g.FolderPath).TrimEnd('/') + "/"))
            .OrderByDescending(g => g.Folder.Length)
            .ToList();
    }

    public int? ActiveAppId { get; private set; }

    /// <summary>
    /// Another program in front (a browser, the desktop, Steam) or this app's own windows keep the current game.
    /// </summary>
    public int? Update(string? foregroundExePath, bool isOwnWindow)
    {
        if (isOwnWindow || string.IsNullOrWhiteSpace(foregroundExePath))
            return ActiveAppId;

        var path = Normalize(foregroundExePath);
        foreach (var (appId, folder) in _folders)
        {
            if (path.StartsWith(folder, _comparison))
            {
                ActiveAppId = appId;
                break;
            }
        }

        return ActiveAppId;
    }

    private static string Normalize(string path) => path.Replace('\\', '/');
}
