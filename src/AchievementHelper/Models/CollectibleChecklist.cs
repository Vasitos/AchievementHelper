using System.Text.Json.Serialization;
using AchievementHelper.ViewModels;

namespace AchievementHelper.Models;

/// <summary>
/// One collectible, power, or story/decision step extracted from a guide source, with its manual completion state.
/// </summary>
public sealed class ChecklistItem : ObservableObject
{
    private bool _done;

    public string Name { get; init; } = string.Empty;
    public string Area { get; init; } = string.Empty;
    public string Hint { get; init; } = string.Empty;
    public string SourceUrl { get; init; } = string.Empty;

    [JsonIgnore]
    public bool HasArea => !string.IsNullOrWhiteSpace(Area);

    [JsonIgnore]
    public bool HasHint => !string.IsNullOrWhiteSpace(Hint);

    [JsonIgnore]
    public bool HasSourceUrl => !string.IsNullOrWhiteSpace(SourceUrl);

    public bool Done
    {
        get => _done;
        set => SetProperty(ref _done, value);
    }
}

/// <summary>
/// A checklist of collectibles, powers, or multi-step requirements saved per game and achievement.
/// </summary>
public sealed class CollectibleChecklist
{
    public int AppId { get; init; }
    public string AchievementApiName { get; init; } = string.Empty;
    public List<ChecklistItem> Items { get; init; } = [];
    public List<GuideSourceLink> ReferenceLinks { get; init; } = [];
    public bool UsedAi { get; init; } = true;
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.UtcNow;
    public int? SteamCounter { get; set; }
    public int? SteamCounterTarget { get; set; }

    [JsonIgnore]
    public int DoneCount => Items.Count(i => i.Done);
}
