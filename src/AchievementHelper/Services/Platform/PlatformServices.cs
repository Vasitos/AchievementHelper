using System.Runtime.InteropServices;

namespace AchievementHelper.Services.Platform;

/// <summary>
/// Adapters for the running system and the name of its download in each release. This is the only place that chooses between Windows and Linux.
/// </summary>
public sealed record PlatformServices(
    ISecretProtector Secrets,
    ISteamLocator SteamLocator,
    string UpdateAssetName,
    IOverlayInterop Overlay,
    IForegroundWindowInspector Foreground)
{
    public static PlatformServices Create() => For(
        OperatingSystem.IsWindows() ? OSPlatform.Windows :
        OperatingSystem.IsLinux() ? OSPlatform.Linux :
        OSPlatform.Create(RuntimeInformation.OSDescription));

    public static PlatformServices For(OSPlatform platform)
    {
#pragma warning disable CA1416 // The Windows adapters are only constructed here; Create() passes the running system.
        if (platform == OSPlatform.Windows)
            return new PlatformServices(new DpapiSecretProtector(), new WindowsSteamLocator(), "AchievementHelper-Portable-x64.exe", new WindowsOverlayInterop(), new WindowsForegroundWindowInspector());
#pragma warning restore CA1416

        if (platform == OSPlatform.Linux)
        {
            return new PlatformServices(
                new LinuxSecretProtector(new LibsecretKeyring(), Path.Combine(AppPaths.DataDirectory, "secret.key")),
                new LinuxSteamLocator(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
                "AchievementHelper-Linux-x64.tar.gz",
                new LinuxOverlayInterop(),
                new LinuxForegroundWindowInspector());
        }

        throw new PlatformNotSupportedException($"Achievement Helper solo funciona en Windows y Linux, no en {platform}.");
    }
}
