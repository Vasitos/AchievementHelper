using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace AchievementHelper.Services.Platform;

/// <summary>
/// Detects active Steam games on Windows without calling <c>OpenProcess</c> on other applications:
/// reads running AppIds from Steam's own <c>HKCU\Software\Valve\Steam</c> registry keys and uses
/// only the foreground window title (<c>GetWindowText</c>) to disambiguate when multiple games are open.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsForegroundWindowInspector : IForegroundWindowInspector
{
    public StringComparison PathComparison => StringComparison.OrdinalIgnoreCase;

    // Intentionally returns null on Windows so we never call OpenProcess on other programs.
    public string? GetForegroundExecutablePath() => null;

    public bool IsCurrentProcess(string? exePath) =>
        exePath is not null && string.Equals(exePath, Environment.ProcessPath, PathComparison);

    public IReadOnlyList<int> GetRunningSteamAppIds()
    {
        var running = new HashSet<int>();
        try
        {
            using var steamKey = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (steamKey?.GetValue("RunningAppID") is int currentId && currentId > 0)
                running.Add(currentId);

            using var appsKey = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\Apps");
            if (appsKey is not null)
            {
                foreach (var subKeyName in appsKey.GetSubKeyNames())
                {
                    if (!int.TryParse(subKeyName, out var appId) || appId <= 0)
                        continue;
                    using var appKey = appsKey.OpenSubKey(subKeyName);
                    if (appKey?.GetValue("Running") is int isRunning && isRunning != 0)
                        running.Add(appId);
                }
            }
        }
        catch
        {
            // Registry unavailable or Steam not running.
        }

        return running.ToList();
    }

    public string? GetForegroundWindowTitle()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero)
            return null;

        var length = GetWindowTextLength(window);
        if (length <= 0)
            return null;

        var buffer = new StringBuilder(length + 1);
        return GetWindowText(window, buffer, buffer.Capacity) > 0 ? buffer.ToString() : null;
    }

    public bool IsForegroundCurrentProcess()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero)
            return false;

        GetWindowThreadProcessId(window, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);
}
