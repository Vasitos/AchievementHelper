namespace AchievementHelper.Services.Platform;

/// <summary>
/// Knows where the Steam client is installed on the current system.
/// </summary>
public interface ISteamLocator
{
    /// <summary>How the file system compares paths.</summary>
    StringComparer PathComparer { get; }

    /// <summary>Existing Steam folders, each one containing "steamapps".</summary>
    IReadOnlyList<string> FindSteamRoots();
}
