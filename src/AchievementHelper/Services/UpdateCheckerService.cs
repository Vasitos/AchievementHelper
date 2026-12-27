using System.Net.Http;
using System.Text.Json;

namespace AchievementHelper.Services;

public sealed record AppUpdateInfo(string LatestVersion, string ReleaseUrl);

/// <summary>
/// Checks GitHub Releases for newer versions of Achievement Helper.
/// </summary>
public sealed class UpdateCheckerService
{
    // Set by -p:Version when semantic-release packages the app.
    public static readonly string CurrentVersion =
        typeof(UpdateCheckerService).Assembly.GetName().Version!.ToString(3);
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/Vasitos/AchievementHelper/releases/latest";

    private readonly HttpClient _http;

    public UpdateCheckerService(HttpClient httpClient)
    {
        _http = httpClient;
    }

    public async Task<AppUpdateInfo?> CheckForUpdateAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return null;

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseLatestReleaseJson(json, CurrentVersion);
        }
        catch
        {
            return null;
        }
    }

    public static AppUpdateInfo? ParseLatestReleaseJson(string json, string currentVersion)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var tag = doc.RootElement.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
            var url = doc.RootElement.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() : null;

            if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(url))
                return null;

            var cleanLatest = tag.Trim().TrimStart('v', 'V');
            var cleanCurrent = currentVersion.Trim().TrimStart('v', 'V');

            if (Version.TryParse(cleanLatest, out var latestVer) &&
                Version.TryParse(cleanCurrent, out var currentVer) &&
                latestVer > currentVer)
            {
                return new AppUpdateInfo(tag.Trim(), url);
            }

            return null;
        }
        catch
        {
            return null;
        }
    }
}
