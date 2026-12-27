using System.Globalization;

namespace AchievementHelper.Models;

/// <summary>
/// Represents a Steam game in the user's library or Steam Store search results.
/// </summary>
public sealed class SteamGame
{
    public int AppId { get; init; }
    public string Name { get; init; } = string.Empty;
    public int PlaytimeMinutes { get; init; }
    public bool IsInstalled { get; set; }

    public string HeaderImageUrl => ArtworkUrl("header.jpg");
    public string HeroImageUrl => ArtworkUrl("library_hero.jpg");
    public string LogoImageUrl => ArtworkUrl("logo.png");
    public string CoverImageUrl => ArtworkUrl("library_600x900.jpg");

    private string ArtworkUrl(string file) =>
        $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{AppId}/{file}";

    public string PlaySteamUrl => $"steam://run/{AppId}";

    public string PlaytimeFormatted => PlaytimeMinutes switch
    {
        <= 0 => string.Empty,
        < 60 => $"{PlaytimeMinutes} min",
        _ => $"{(PlaytimeMinutes / 60.0).ToString("0.0", CultureInfo.InvariantCulture)} h"
    };

    public override string ToString() => $"{Name} ({AppId})";
}
