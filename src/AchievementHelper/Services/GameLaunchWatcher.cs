namespace AchievementHelper.Services;

/// <summary>
/// Tracks which Steam games are currently running so the overlay can open automatically when a new game starts,
/// without re-opening if the user manually closes the overlay while that same game is still running.
/// </summary>
public sealed class GameLaunchWatcher
{
    private readonly HashSet<int> _running = [];

    /// <summary>
    /// Updates the set of running AppIds and returns the AppId of a newly launched game, or null if none started.
    /// </summary>
    public int? Update(IReadOnlyCollection<int> runningAppIds)
    {
        int? newlyStarted = null;
        foreach (var id in runningAppIds)
        {
            if (id > 0 && !_running.Contains(id) && newlyStarted is null)
                newlyStarted = id;
        }

        _running.Clear();
        foreach (var id in runningAppIds)
        {
            if (id > 0)
                _running.Add(id);
        }

        return newlyStarted;
    }
}
