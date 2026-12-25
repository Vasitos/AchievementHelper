namespace AchievementHelper.Models;

/// <summary>
/// Represents a clickable source or search link associated with an achievement guide.
/// </summary>
public sealed class GuideSourceLink
{
    public string Title { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string SourceName { get; init; } = string.Empty;
    public bool IsDirectReference { get; init; } = true;
}
