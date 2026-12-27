namespace AchievementHelper.Models;

/// <summary>
/// A Steam account that has signed in to the Steam client on this computer.
/// </summary>
public sealed record SteamAccount(string SteamId64, string Name);
