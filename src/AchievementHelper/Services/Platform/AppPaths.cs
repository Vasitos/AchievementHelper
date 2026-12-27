namespace AchievementHelper.Services.Platform;

/// <summary>
/// Where the app keeps its files: %LOCALAPPDATA%\AchievementHelper on Windows,
/// $XDG_DATA_HOME/AchievementHelper (~/.local/share by default) on Linux.
/// </summary>
public static class AppPaths
{
    // Create: on Linux GetFolderPath returns "" when the folder does not exist yet.
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "AchievementHelper");

    /// <summary>Creates a folder only the user can open. Windows profiles already have that protection.</summary>
    public static void CreatePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(path);
        else
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public static void RestrictToOwner(string path)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
