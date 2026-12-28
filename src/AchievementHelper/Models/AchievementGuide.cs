using System.Text.Json.Serialization;

namespace AchievementHelper.Models;

/// <summary>
/// Extracted mini-guide and source links explaining how to unlock a Steam achievement.
/// </summary>
public sealed record AchievementGuide
{
    public string AchievementApiName { get; init; } = string.Empty;
    /// <summary>Language of the app when it was made. Guides saved before the app had languages are in Spanish.</summary>
    public string Language { get; init; } = "es";
    public string SummaryText { get; init; } = string.Empty;
    public List<GuideSourceLink> Sources { get; init; } = new();
    public List<GuideSourceLink> FallbackSearchLinks { get; init; } = new();
    public List<string> ImageUrls { get; init; } = new();
    public DateTimeOffset FetchedAt { get; init; } = DateTimeOffset.Now;
    public bool HasExtractedContent { get; init; }
    public bool IsAiEnhanced { get; init; }
    /// <summary>The AI used only the sources. Summaries saved before this rule can have invented steps, so they are made again.</summary>
    public bool AiUsedOnlySources { get; init; }
    /// <summary>The AI could not answer, so it is asked again the next time the guide opens.</summary>
    public bool AiFailed { get; init; }
    /// <summary>Why the guide is incomplete. Not saved, because it can work the next time.</summary>
    [JsonIgnore]
    public string? Notice { get; init; }
    /// <summary>Uncondensed source excerpts before AI summarization, used to extract collectible checklists accurately.</summary>
    [JsonIgnore]
    public string? RawSourceText { get; init; }
}
