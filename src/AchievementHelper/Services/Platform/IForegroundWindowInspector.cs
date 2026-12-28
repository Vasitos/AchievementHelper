namespace AchievementHelper.Services.Platform;

/// <summary>
/// Tells which program or Steam game is currently active in front, without opening handles to other processes on Windows.
/// </summary>
public interface IForegroundWindowInspector
{
    /// <summary>How the file system compares paths.</summary>
    StringComparison PathComparison { get; }

    /// <summary>Full path of the program in front (used on Linux/X11), or null when not used or unavailable.</summary>
    string? GetForegroundExecutablePath();

    /// <summary>True when the given executable path is this app itself.</summary>
    bool IsCurrentProcess(string? exePath);

    /// <summary>Steam AppIds currently marked as running in the local Steam client state (Windows registry), or empty if unsupported.</summary>
    IReadOnlyList<int> GetRunningSteamAppIds() => [];

    /// <summary>Title of the window currently in front, or null when unavailable.</summary>
    string? GetForegroundWindowTitle() => null;

    /// <summary>True when the window currently in front belongs to this application.</summary>
    bool IsForegroundCurrentProcess() => false;
}
