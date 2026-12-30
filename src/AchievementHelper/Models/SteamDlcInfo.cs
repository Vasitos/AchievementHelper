namespace AchievementHelper.Models;

/// <summary>
/// A DLC listed in Steam for a game, together with whether the current user owns it (<c>null</c> when ownership could not be verified).
/// </summary>
public sealed record SteamDlcInfo(int AppId, string Name, bool? IsOwned = null);
