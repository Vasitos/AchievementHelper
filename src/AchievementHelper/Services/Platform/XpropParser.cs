using System.Text.RegularExpressions;

namespace AchievementHelper.Services.Platform;

/// <summary>
/// Reads the answers of <c>xprop</c> and the command line of Wine/Proton processes. No process is started here.
/// </summary>
public static partial class XpropParser
{
    /// <summary>Id of the window in front from "_NET_ACTIVE_WINDOW(WINDOW): window id # 0x4a00007", or null.</summary>
    public static string? ParseWindowId(string output)
    {
        var match = WindowIdRegex().Match(output ?? string.Empty);
        if (!match.Success)
            return null;
        var id = match.Groups["id"].Value;
        return long.Parse(id.AsSpan(2), System.Globalization.NumberStyles.HexNumber) == 0 ? null : id;
    }

    public static int? ParsePid(string output)
    {
        var match = PidRegex().Match(output ?? string.Empty);
        return match.Success && int.TryParse(match.Groups["pid"].Value, out var pid) ? pid : null;
    }

    /// <summary>
    /// True when the Linux process executable is Wine, Proton, or Steam's compatibility wrapper.
    /// </summary>
    public static bool IsWineOrProtonExecutable(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            return false;

        var fileName = Path.GetFileName(exePath.Replace('\\', '/'));
        return fileName.StartsWith("wine", StringComparison.OrdinalIgnoreCase)
               || fileName.Contains("proton", StringComparison.OrdinalIgnoreCase)
               || fileName.Equals("reaper", StringComparison.OrdinalIgnoreCase)
               || fileName.StartsWith("pressure-vessel", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A game run by Proton is a Wine process, so its own file says nothing. The game path is in its command line, as "Z:\home\...\steamapps\common\...".
    /// </summary>
    public static string? GamePathFromCommandLine(IEnumerable<string> arguments)
    {
        foreach (var argument in arguments)
        {
            var path = argument.Replace('\\', '/');
            if (path.Length > 2 && path[1] == ':' && char.IsAsciiLetter(path[0]))
                path = path[2..];
            if (path.StartsWith('/') && path.Contains("/steamapps/common/", StringComparison.Ordinal))
                return path;
        }

        return null;
    }

    [GeneratedRegex(@"window id # (?<id>0x[0-9a-fA-F]+)")]
    private static partial Regex WindowIdRegex();

    [GeneratedRegex(@"=\s*(?<pid>\d+)")]
    private static partial Regex PidRegex();
}
