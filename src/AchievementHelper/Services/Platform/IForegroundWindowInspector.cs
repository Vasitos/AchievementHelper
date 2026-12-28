namespace AchievementHelper.Services.Platform;

/// <summary>
/// Tells which program has the window in front, to know which game the user is playing.
/// </summary>
public interface IForegroundWindowInspector
{
    /// <summary>How the file system compares paths.</summary>
    StringComparison PathComparison { get; }

    /// <summary>Full path of the program in front, or null when the system cannot tell.</summary>
    string? GetForegroundExecutablePath();

    /// <summary>True when the path is this app itself, so its own windows never change the active game.</summary>
    bool IsCurrentProcess(string? exePath);
}
