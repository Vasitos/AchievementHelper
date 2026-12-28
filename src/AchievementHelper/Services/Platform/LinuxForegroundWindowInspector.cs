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
            if (XpropParser.IsWineOrProtonExecutable(exe))
            {
                var arguments = File.ReadAllText($"/proc/{pid}/cmdline").Split('\0', StringSplitOptions.RemoveEmptyEntries);
                return XpropParser.GamePathFromCommandLine(arguments) ?? exe;
            }

            return exe;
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

        using var cts = new CancellationTokenSource(500);
        try
        {
            var outputTask = process.StandardOutput.ReadToEndAsync(cts.Token);
            process.WaitForExitAsync(cts.Token).GetAwaiter().GetResult();
            return outputTask.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* Process already exited */ }
            throw new TimeoutException($"{fileName} did not answer.");
        }
    }
}
