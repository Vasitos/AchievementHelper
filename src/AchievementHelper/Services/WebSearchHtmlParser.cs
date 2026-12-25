using System.Net;
using System.Text.RegularExpressions;

namespace AchievementHelper.Services;

public sealed record WebSearchResultItem(string Title, string Url, string Snippet, string Domain);

/// <summary>
/// Pure HTML parser for DuckDuckGo HTML search results (no API key required).
/// </summary>
public static partial class WebSearchHtmlParser
{
    [GeneratedRegex(@"<a\b[^>]*class\s*=\s*[""'][^""']*\bresult__a\b[^""']*[""'][^>]*href\s*=\s*[""'](?<href>[^""']+)[""'][^>]*>(?<title>.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ResultLinkRegex();

    [GeneratedRegex(@"<a\b[^>]*class\s*=\s*[""'][^""']*\bresult__snippet\b[^""']*[""'][^>]*>(?<snippet>.*?)</a>|<div\b[^>]*class\s*=\s*[""'][^""']*\bresult__snippet\b[^""']*[""'][^>]*>(?<snippet>.*?)</div>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ResultSnippetRegex();

    public static List<WebSearchResultItem> ParseDuckDuckGoHtmlResults(string html)
    {
        var results = new List<WebSearchResultItem>();
        if (string.IsNullOrWhiteSpace(html))
            return results;

        var linkMatches = ResultLinkRegex().Matches(html);
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < linkMatches.Count; i++)
        {
            var m = linkMatches[i];
            var rawHref = WebUtility.HtmlDecode(m.Groups["href"].Value.Trim());
            var resolvedUrl = DecodeDuckDuckGoRedirect(rawHref);

            if (!IsValidPublicWebUrl(resolvedUrl) || !seenUrls.Add(resolvedUrl))
                continue;

            if (resolvedUrl.Contains("duckduckgo.com/y.js", StringComparison.OrdinalIgnoreCase))
                continue;

            var title = SteamGuideHtmlParser.CleanHtmlToSingleLine(m.Groups["title"].Value);
            if (string.IsNullOrWhiteSpace(title))
                continue;

            int windowStart = m.Index;
            int windowEnd = (i + 1 < linkMatches.Count)
                ? linkMatches[i + 1].Index
                : Math.Min(html.Length, windowStart + 2500);
            var slice = html.Substring(windowStart, windowEnd - windowStart);

            var snippetMatch = ResultSnippetRegex().Match(slice);
            var snippet = snippetMatch.Success
                ? SteamGuideHtmlParser.CleanHtmlToSingleLine(snippetMatch.Groups["snippet"].Value)
                : string.Empty;

            var domain = Uri.TryCreate(resolvedUrl, UriKind.Absolute, out var uri) ? uri.Host : string.Empty;
            results.Add(new WebSearchResultItem(title, resolvedUrl, snippet, domain));
        }

        return results;
    }

    public static string DecodeDuckDuckGoRedirect(string rawHref)
    {
        if (string.IsNullOrWhiteSpace(rawHref))
            return string.Empty;

        var normalized = rawHref.StartsWith("//", StringComparison.Ordinal)
            ? "https:" + rawHref
            : rawHref;

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
            return string.Empty;

        if (uri.Host.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.StartsWith("/l/", StringComparison.OrdinalIgnoreCase))
        {
            var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in query)
            {
                var kv = part.Split('=', 2);
                if (kv.Length == 2 && kv[0].Equals("uddg", StringComparison.OrdinalIgnoreCase))
                    return Uri.UnescapeDataString(kv[1]);
            }
        }

        return uri.AbsoluteUri;
    }

    private static bool IsValidPublicWebUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
