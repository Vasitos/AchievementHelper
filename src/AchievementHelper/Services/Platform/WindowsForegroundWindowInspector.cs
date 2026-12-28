using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace AchievementHelper.Services.Platform;

[SupportedOSPlatform("windows")]
public sealed class WindowsForegroundWindowInspector : IForegroundWindowInspector
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    public StringComparison PathComparison => StringComparison.OrdinalIgnoreCase;

    public string? GetForegroundExecutablePath()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero)
            return null;
        GetWindowThreadProcessId(window, out var pid);
        if (pid == 0)
            return null;

        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero)
            return null; // Elevated or protected programs: the active game stays as it was.
        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(process, 0, buffer, ref size) ? buffer.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    public bool IsCurrentProcess(string? exePath) =>
        exePath is not null && string.Equals(exePath, Environment.ProcessPath, PathComparison);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
