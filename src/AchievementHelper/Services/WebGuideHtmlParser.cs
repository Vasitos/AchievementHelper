using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AchievementHelper.Services;

/// <summary>
/// Pure HTML/MediaWiki parser for public web and wiki collectible guides (PowerPyx, Fandom, IGN, Game8, StrategyWiki).
/// </summary>
public static partial class WebGuideHtmlParser
{
    public static string? ExtractMediaWikiParsedHtml(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("parse", out var parse) || !parse.TryGetProperty("text", out var text))
                return null;
            return text.ValueKind == JsonValueKind.String
                ? text.GetString()
                : text.ValueKind == JsonValueKind.Object && text.TryGetProperty("*", out var star) ? star.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    public static string? TryBuildFandomApiUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.Host.EndsWith(".fandom.com", StringComparison.OrdinalIgnoreCase))
            return null;
        var idx = uri.AbsolutePath.IndexOf("/wiki/", StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return null;
        var page = uri.AbsolutePath[(idx + 6)..].Trim('/');
        return string.IsNullOrWhiteSpace(page)
            ? null
            : $"{uri.Scheme}://{uri.Host}{uri.AbsolutePath[..idx]}/api.php?action=parse&page={Uri.EscapeDataString(Uri.UnescapeDataString(page))}&prop=text&format=json";
    }

    public static List<ChecklistSourceSection> ExtractSections(string html, string pageUrl, string fallbackTitle = "")
    {
        var sections = new List<ChecklistSourceSection>();
        if (string.IsNullOrWhiteSpace(html) || string.IsNullOrWhiteSpace(pageUrl))
            return sections;

        var normalized = UnescapeJsonHtml(html);
        var title = TitleTagRegex().Match(normalized) is { Success: true } tm ? CleanInline(tm.Groups["t"].Value) : fallbackTitle;
        var body = MainOrArticleRegex().Match(normalized) is { Success: true } am ? am.Groups["body"].Value : normalized;
        body = NoiseBlockRegex().Replace(body, "\n");

        var headings = HeadingRegex().Matches(body);
        if (headings.Count == 0)
        {
            var text = HtmlToLines(body);
            if (text.Length >= 40)
                sections.Add(new ChecklistSourceSection(title, string.Empty, pageUrl, text, IsDedicatedGuide: true));
            return sections;
        }

        for (int i = 0; i < headings.Count; i++)
        {
            var heading = CleanInline(headings[i].Groups["text"].Value);
            var start = headings[i].Index + headings[i].Length;
            var end = i + 1 < headings.Count ? headings[i + 1].Index : body.Length;
            if (end <= start)
                continue;
            var chunk = HtmlToLines(body[start..end]);
            if (chunk.Length >= 15)
                sections.Add(new ChecklistSourceSection(title, heading, pageUrl, $"{heading}\n{chunk}", IsDedicatedGuide: true));
        }

        return sections;
    }

    public static List<string> ExtractSubGuideLinks(string html, string pageUrl, IReadOnlyList<string> subjectTerms)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(html) || !Uri.TryCreate(pageUrl, UriKind.Absolute, out var baseUri) || subjectTerms.Count == 0)
            return results;

        var baseClean = baseUri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { baseClean };

        foreach (Match m in AnchorHrefRegex().Matches(UnescapeJsonHtml(html)))
        {
            var href = WebUtility.HtmlDecode(m.Groups["href"].Value).Trim();
            if (string.IsNullOrWhiteSpace(href) || href.StartsWith('#') || href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!Uri.TryCreate(baseUri, href, out var resolved)
                || !resolved.Host.Equals(baseUri.Host, StringComparison.OrdinalIgnoreCase)
                || (resolved.Scheme != Uri.UriSchemeHttps && resolved.Scheme != Uri.UriSchemeHttp))
                continue;

            var cleanUrl = resolved.GetLeftPart(UriPartial.Path).TrimEnd('/');
            var label = CleanInline(m.Groups["label"].Value);
            if (subjectTerms.Any(t => t.Length >= 4 && (cleanUrl.Contains(t, StringComparison.OrdinalIgnoreCase) || label.Contains(t, StringComparison.OrdinalIgnoreCase)))
                && seen.Add(cleanUrl))
                results.Add(cleanUrl);
        }

        return results;
    }

    private static string UnescapeJsonHtml(string html) =>
        html.Contains("\\u003c", StringComparison.OrdinalIgnoreCase)
            ? html.Replace("\\u003c", "<", StringComparison.OrdinalIgnoreCase)
                  .Replace("\\u003e", ">", StringComparison.OrdinalIgnoreCase)
                  .Replace("\\u0026", "&", StringComparison.OrdinalIgnoreCase)
                  .Replace("\\\"", "\"", StringComparison.Ordinal)
            : html;

    private static string HtmlToLines(string html)
    {
        var text = WebUtility.HtmlDecode(TagRegex().Replace(BlockBreakRegex().Replace(TableCellEndRegex().Replace(html, " — "), "\n"), " ")).Replace('\u00A0', ' ');
        return string.Join("\n", text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => SpacesRegex().Replace(l, " ").Trim().TrimEnd('—').Trim())
            .Where(l => l.Length > 0));
    }

    private static string CleanInline(string html) =>
        SpacesRegex().Replace(WebUtility.HtmlDecode(TagRegex().Replace(html, " ")), " ").Trim();

    [GeneratedRegex(@"<title[^>]*>(?<t>[\s\S]*?)</title>", RegexOptions.IgnoreCase)] private static partial Regex TitleTagRegex();
    [GeneratedRegex(@"<(?:article|main)\b[^>]*>(?<body>[\s\S]*?)</(?:article|main)>", RegexOptions.IgnoreCase)] private static partial Regex MainOrArticleRegex();
    [GeneratedRegex(@"<(?:script|style|nav|footer|aside|header|noscript|svg|form)\b[^>]*>[\s\S]*?</(?:script|style|nav|footer|aside|header|noscript|svg|form)>", RegexOptions.IgnoreCase)] private static partial Regex NoiseBlockRegex();
    [GeneratedRegex(@"<h[23]\b[^>]*>(?<text>[\s\S]*?)</h[23]>", RegexOptions.IgnoreCase)] private static partial Regex HeadingRegex();
    [GeneratedRegex(@"<a\b[^>]*href=""(?<href>[^""]+)""[^>]*>(?<label>[\s\S]{0,160}?)</a>", RegexOptions.IgnoreCase)] private static partial Regex AnchorHrefRegex();
    [GeneratedRegex(@"</td>\s*", RegexOptions.IgnoreCase)] private static partial Regex TableCellEndRegex();
    [GeneratedRegex(@"</?(?:p|div|li|br|tr|h[1-6]|dt|dd|blockquote)\b[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex BlockBreakRegex();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex TagRegex();
    [GeneratedRegex(@"[ \t\r]+")] private static partial Regex SpacesRegex();
}
