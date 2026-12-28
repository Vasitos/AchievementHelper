using System.Diagnostics;

namespace AchievementHelper.Services.Platform;

/// <summary>
/// Asks X11 (through <c>xprop</c>) which window is in front. Without X11 or <c>xprop</c> it gives null and the active game never changes by itself.
/// </summary>
public sealed class LinuxForegroundWindowInspector : IForegroundWindowInspector
{
    public StringComparison PathComparison => StringComparison.Ordinal;

    public string? GetForegroundExecutablePath()
    {
        try
        {
            var windowId = XpropParser.ParseWindowId(Run("xprop", "-root _NET_ACTIVE_WINDOW"));
            if (windowId is null)
                return null;
            if (XpropParser.ParsePid(Run("xprop", $"-id {windowId} _NET_WM_PID")) is not int pid)
                return null;

            var exe = File.ResolveLinkTarget($"/proc/{pid}/exe", returnFinalTarget: true)?.FullName;
            var arguments = File.ReadAllText($"/proc/{pid}/cmdline").Split('\0', StringSplitOptions.RemoveEmptyEntries);
            return XpropParser.GamePathFromCommandLine(arguments) ?? exe;
        }
        catch
        {
            return null; // No X11, no xprop or a process that just closed.
        }
    }

    public bool IsCurrentProcess(string? exePath) =>
        exePath is not null && string.Equals(exePath, Environment.ProcessPath, PathComparison);

    private static string Run(string fileName, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        }) ?? throw new InvalidOperationException($"{fileName} did not start.");
        var output = process.StandardOutput.ReadToEnd();
        if (!process.WaitForExit(500))
        {
            process.Kill();
            throw new TimeoutException($"{fileName} did not answer.");
        }

        return output;
    }
}
