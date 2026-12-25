namespace AchievementHelper.Models;

/// <summary>
/// User-defined priority pin and category tag (Perdible, Multijugador, DLC) for a Steam achievement.
/// </summary>
public sealed class AchievementNote
{
    public bool IsPinned { get; set; }
    public string Tag { get; set; } = string.Empty;
}
