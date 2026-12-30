namespace AchievementHelper.Models;

/// <summary>
/// A DLC listed for a Steam game, together with whether the current user owns it (<c>null</c> when ownership could not be verified)
/// and, when known from SteamHunters, the exact achievement API names belonging to that DLC.
/// </summary>
public sealed record SteamDlcInfo(
    int AppId,
    string Name,
    bool? IsOwned = null,
    IReadOnlyList<string>? AchievementApiNames = null);
