namespace AchievementHelper.Models;

/// <summary>
/// A Steam account with its public name and picture. Accounts detected on this computer have no picture.
/// </summary>
public sealed record SteamAccount(string SteamId64, string Name, string AvatarUrl = "");
