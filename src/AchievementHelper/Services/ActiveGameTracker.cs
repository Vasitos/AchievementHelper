using System.Text;

namespace AchievementHelper.Services;

/// <summary>
/// Tells which installed Steam game is being played: either from the foreground executable path (Linux)
/// or from Steam's running AppIds + foreground window title (Windows, avoiding OpenProcess).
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

    /// <summary>
    /// Determines the active game from Steam's running AppIds and the foreground window title.
    /// If only one Steam game is running, it is selected directly; if multiple games are running,
    /// the one whose name best matches the foreground window title wins.
    /// </summary>
    public int? UpdateFromRunningGames(
        IReadOnlyList<(int AppId, string Name)> runningGames,
        string? foregroundWindowTitle,
        bool isOwnWindow)
    {
        if (isOwnWindow || runningGames.Count == 0)
            return ActiveAppId;

        if (runningGames.Count == 1)
        {
            ActiveAppId = runningGames[0].AppId;
            return ActiveAppId;
        }

        if (string.IsNullOrWhiteSpace(foregroundWindowTitle))
            return ActiveAppId;

        var normalizedTitle = NormalizeTitle(foregroundWindowTitle);
        if (normalizedTitle.Length == 0)
            return ActiveAppId;

        // Exact normalized title match first, then longest name contained in the window title (or vice versa).
        int? bestAppId = null;
        var bestScore = -1;
        foreach (var (appId, name) in runningGames)
        {
            var normalizedName = NormalizeTitle(name);
            if (normalizedName.Length == 0)
                continue;

            int score = -1;
            if (string.Equals(normalizedTitle, normalizedName, StringComparison.Ordinal))
                score = 10_000 + normalizedName.Length;
            else if (normalizedTitle.Contains(normalizedName, StringComparison.Ordinal))
                score = 1_000 + normalizedName.Length;
            else if (normalizedTitle.Length >= 4 && normalizedName.Contains(normalizedTitle, StringComparison.Ordinal))
                score = normalizedTitle.Length;

            if (score > bestScore)
            {
                bestScore = score;
                bestAppId = appId;
            }
        }

        if (bestAppId is int matched)
            ActiveAppId = matched;

        return ActiveAppId;
    }

    private static string Normalize(string path) => path.Replace('\\', '/');

    private static string NormalizeTitle(string text)
    {
        var sb = new StringBuilder(text.Length);
        var lastWasSpace = true;
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
        }

        return sb.ToString().Trim();
    }
}
