using System.Text.Json.Serialization;

namespace AchievementHelper.Models;

/// <summary>
/// Extracted mini-guide and source links explaining how to unlock a Steam achievement.
/// </summary>
public sealed class AchievementGuide
{
    public string AchievementApiName { get; init; } = string.Empty;
    /// <summary>Language of the app when it was made. Guides saved before the app had languages are in Spanish.</summary>
    public string Language { get; init; } = "es";
    public string SummaryText { get; init; } = string.Empty;
    public string? RevealedDescription { get; init; }
    public List<GuideSourceLink> Sources { get; init; } = new();
    public List<GuideSourceLink> FallbackSearchLinks { get; init; } = new();
    public List<string> ImageUrls { get; init; } = new();
    public DateTimeOffset FetchedAt { get; init; } = DateTimeOffset.Now;
    public bool HasExtractedContent { get; init; }
    public bool IsAiEnhanced { get; init; }
    /// <summary>Why the AI made no summary. Not saved, because it can work the next time.</summary>
    [JsonIgnore]
    public string? AiNotice { get; init; }
}
