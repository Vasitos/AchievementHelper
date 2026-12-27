using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AchievementHelper.Services;

/// <summary>
/// Finds the pictures of newer games. Steam keeps them in a folder with a different code for each picture,
/// so the usual address, made only with the AppID, does not exist. Needs no API key.
/// </summary>
public sealed partial class SteamArtwork(HttpClient http)
{
    private readonly ConcurrentDictionary<int, Lazy<Task<Dictionary<string, string>>>> _byApp = new();

    /// <summary>The real address for a usual one that failed. Null if Steam has no such picture.</summary>
    public async Task<string?> FindAsync(string usualUrl, CancellationToken ct = default)
    {
        var match = UsualAddress().Match(usualUrl);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var appId))
            return null;

        // The list, the shelf and the header ask for the same game: one request is enough.
        // It does not use ct, because the row that asked first can disappear while others wait.
        var request = _byApp.GetOrAdd(appId, id => new(() => LoadAsync(id)));
        try
        {
            return (await request.Value.WaitAsync(ct).ConfigureAwait(false)).GetValueOrDefault(match.Groups[2].Value);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _byApp.TryRemove(new(appId, request)); // Without a connection now, it can work later.
            return null;
        }
    }

    private async Task<Dictionary<string, string>> LoadAsync(int appId)
    {
        var request = JsonSerializer.Serialize(new
        {
            ids = new[] { new { appid = appId } },
            context = new { language = "english", country_code = "US" },
            data_request = new { include_assets = true }
        });
        var json = await http.GetStringAsync($"https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json={Uri.EscapeDataString(request)}").ConfigureAwait(false);
        return SteamApiParser.ParseStoreArtworkJson(json);
    }

    [GeneratedRegex(@"^https://shared\.akamai\.steamstatic\.com/store_item_assets/steam/apps/(\d+)/([^/?]+)$")]
    private static partial Regex UsualAddress();
}
