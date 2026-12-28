using System.Text.Json.Serialization;
using AchievementHelper.ViewModels;

namespace AchievementHelper.Models;

/// <summary>
/// One collectible item extracted from a guide source, with its manual completion state.
/// </summary>
public sealed class ChecklistItem : ObservableObject
{
    private bool _done;

    public string Name { get; init; } = string.Empty;
    public string Hint { get; init; } = string.Empty;
    public string SourceUrl { get; init; } = string.Empty;

    public bool Done
    {
        get => _done;
        set => SetProperty(ref _done, value);
    }
}

/// <summary>
/// A collectible checklist generated from an achievement's guide sources and saved per game and achievement.
/// </summary>
public sealed class CollectibleChecklist
{
    public int AppId { get; init; }
    public string AchievementApiName { get; init; } = string.Empty;
    public List<ChecklistItem> Items { get; init; } = [];
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.UtcNow;
    public int? SteamCounter { get; set; }
    public int? SteamCounterTarget { get; set; }

    [JsonIgnore]
    public int DoneCount => Items.Count(i => i.Done);
}
