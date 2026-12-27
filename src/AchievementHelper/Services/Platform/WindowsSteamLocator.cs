using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AchievementHelper.Services.Platform;

[SupportedOSPlatform("windows")]
public sealed class WindowsSteamLocator : ISteamLocator
{
    public StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;

    public IReadOnlyList<string> FindSteamRoots()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var val = key?.GetValue("SteamPath") as string;
            if (!string.IsNullOrWhiteSpace(val) && Directory.Exists(val))
                return [val.Replace('/', '\\')];
        }
        catch
        {
            // Ignore registry access issues
        }

        const string defaultPath = @"C:\Program Files (x86)\Steam";
        return Directory.Exists(defaultPath) ? [defaultPath] : [];
    }
}
