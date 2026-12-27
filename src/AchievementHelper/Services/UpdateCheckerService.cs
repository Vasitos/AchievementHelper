using System.Net.Http;
using System.Text.Json;

namespace AchievementHelper.Services;

public sealed record AppUpdateAsset(string Name, string Url, string Sha256);

public sealed record AppUpdateInfo(string LatestVersion, string ReleaseUrl, IReadOnlyList<AppUpdateAsset>? Assets = null);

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

    /// <summary>The newer version, or null if there is none. Throws if GitHub does not answer.</summary>
    public async Task<AppUpdateInfo?> CheckForUpdateAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return ParseLatestReleaseJson(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false), CurrentVersion);
    }

    public static bool IsNewer(string version, string currentVersion) =>
        Version.TryParse(version.Trim().TrimStart('v', 'V'), out var latest) &&
        Version.TryParse(currentVersion.Trim().TrimStart('v', 'V'), out var current) &&
        latest > current;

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

            if (!IsNewer(tag, currentVersion))
                return null;

            var assets = new List<AppUpdateAsset>();
            if (doc.RootElement.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    if (asset.TryGetProperty("name", out var name) && asset.TryGetProperty("browser_download_url", out var download) &&
                        asset.TryGetProperty("digest", out var digest) && digest.GetString() is { } hash && hash.StartsWith("sha256:", StringComparison.Ordinal))
                        assets.Add(new AppUpdateAsset(name.GetString() ?? string.Empty, download.GetString() ?? string.Empty, hash["sha256:".Length..]));
                }
            }

            return new AppUpdateInfo(tag.Trim(), url, assets);
        }
        catch
        {
            return null;
        }
    }
}
