using System.Net;
using System.Text.RegularExpressions;

namespace AchievementHelper.Services;

/// <summary>
/// Pure HTML parser that extracts zone-grouped readable sections and hub sub-page links from public web/wiki
/// collectible guides (PowerPyx, Fandom, IGN, Game8, StrategyWiki) without external dependencies.
/// </summary>
public static partial class WebGuideHtmlParser
{
    /// <summary>
    /// Extracts the clean article HTML returned by Fandom/MediaWiki's <c>api.php?action=parse&amp;prop=text&amp;format=json</c>.
    /// </summary>
    public static string? ExtractMediaWikiParsedHtml(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("parse", out var parse)
                && parse.TryGetProperty("text", out var text))
            {
                if (text.ValueKind == System.Text.Json.JsonValueKind.String)
                    return text.GetString();
                if (text.ValueKind == System.Text.Json.JsonValueKind.Object && text.TryGetProperty("*", out var star))
                    return star.GetString();
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Not a MediaWiki JSON response.
        }

        return null;
    }

    /// <summary>
    /// Builds the public MediaWiki parse API URL for a <c>*.fandom.com/wiki/Page</c> link, or null for non-Fandom URLs.
    /// </summary>
    public static string? TryBuildFandomApiUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;
        if (!uri.Host.EndsWith(".fandom.com", StringComparison.OrdinalIgnoreCase))
            return null;

        var marker = "/wiki/";
        var idx = uri.AbsolutePath.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return null;

        var page = uri.AbsolutePath[(idx + marker.Length)..].Trim('/');
        if (string.IsNullOrWhiteSpace(page))
            return null;

        var prefix = uri.AbsolutePath[..idx]; // preserves language prefix like /es/wiki/...
        return $"{uri.Scheme}://{uri.Host}{prefix}/api.php?action=parse&page={Uri.EscapeDataString(Uri.UnescapeDataString(page))}&prop=text&format=json";
    }

    public static List<ChecklistSourceSection> ExtractSections(string html, string pageUrl, string fallbackTitle = "")
    {
        var sections = new List<ChecklistSourceSection>();
        if (string.IsNullOrWhiteSpace(html) || string.IsNullOrWhiteSpace(pageUrl))
            return sections;

        var normalizedHtml = UnescapeJsonHtmlIfNeeded(html);
        var titleMatch = TitleTagRegex().Match(normalizedHtml);
        var pageTitle = titleMatch.Success
            ? CleanInline(titleMatch.Groups["t"].Value)
            : fallbackTitle;

        // Keep <main> or <article> when present so navigation/sidebars don't pollute collectible lists.
        var articleMatch = MainOrArticleRegex().Match(normalizedHtml);
        var body = articleMatch.Success ? articleMatch.Groups["body"].Value : normalizedHtml;

        // Strip scripts, styles, nav, footer, aside, svg.
        body = NoiseBlockRegex().Replace(body, "\n");

        // Split by <h2> / <h3> headings so each zone/chapter becomes its own ChecklistSourceSection.
        var headingMatches = HeadingRegex().Matches(body);
        if (headingMatches.Count == 0)
        {
            var text = HtmlToLines(body);
            if (text.Length >= 40)
                sections.Add(new ChecklistSourceSection(pageTitle, string.Empty, pageUrl, text, IsDedicatedGuide: true));
            return sections;
        }

        for (int i = 0; i < headingMatches.Count; i++)
        {
            var heading = CleanInline(headingMatches[i].Groups["text"].Value);
            var start = headingMatches[i].Index + headingMatches[i].Length;
            var end = i + 1 < headingMatches.Count ? headingMatches[i + 1].Index : body.Length;
            if (end <= start)
                continue;

            var chunkHtml = body[start..end];
            var chunkText = HtmlToLines(chunkHtml);
            if (chunkText.Length < 15)
                continue;

            var combinedText = $"{heading}\n{chunkText}";
            sections.Add(new ChecklistSourceSection(pageTitle, heading, pageUrl, combinedText, IsDedicatedGuide: true));
        }

        return sections;
    }

    /// <summary>
    /// Extracts same-domain sub-page URLs from a wiki hub page (e.g. IGN's "Chirpers_-_Vavilov_Complex",
    /// "Chirpers_-_VDNH") whose URL or link text mentions any of <paramref name="subjectTerms"/>.
    /// </summary>
    public static List<string> ExtractSubGuideLinks(string html, string pageUrl, IReadOnlyList<string> subjectTerms)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(html) || !Uri.TryCreate(pageUrl, UriKind.Absolute, out var baseUri) || subjectTerms.Count == 0)
            return results;

        var normalized = UnescapeJsonHtmlIfNeeded(html);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { pageUrl.TrimEnd('/') };

        foreach (Match m in AnchorHrefRegex().Matches(normalized))
        {
            var href = WebUtility.HtmlDecode(m.Groups["href"].Value).Trim();
            var label = CleanInline(m.Groups["label"].Value);
            if (string.IsNullOrWhiteSpace(href) || href.StartsWith('#') || href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
                continue;

            if (!Uri.TryCreate(baseUri, href, out var resolved))
                continue;
            if (!resolved.Host.Equals(baseUri.Host, StringComparison.OrdinalIgnoreCase))
                continue;
            if (resolved.Scheme != Uri.UriSchemeHttps && resolved.Scheme != Uri.UriSchemeHttp)
                continue;

            var cleanUrl = resolved.GetLeftPart(UriPartial.Path).TrimEnd('/');
            if (cleanUrl.Equals(baseUri.GetLeftPart(UriPartial.Path).TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                continue;

            var matchesSubject = subjectTerms.Any(t =>
                t.Length >= 4 && (cleanUrl.Contains(t, StringComparison.OrdinalIgnoreCase)
                                  || label.Contains(t, StringComparison.OrdinalIgnoreCase)));
            if (!matchesSubject)
                continue;

            if (seen.Add(cleanUrl))
                results.Add(cleanUrl);
        }

        return results;
    }

    private static string UnescapeJsonHtmlIfNeeded(string html)
    {
        if (!html.Contains("\\u003c", StringComparison.OrdinalIgnoreCase))
            return html;

        return html
            .Replace("\\u003c", "<", StringComparison.OrdinalIgnoreCase)
            .Replace("\\u003e", ">", StringComparison.OrdinalIgnoreCase)
            .Replace("\\u0026", "&", StringComparison.OrdinalIgnoreCase)
            .Replace("\\\"", "\"", StringComparison.Ordinal);
    }

    private static string HtmlToLines(string html)
    {
        // Keep table cells cleanly separated so Wiki/IGN/PowerPyx collectible tables become "1 — Name — Location".
        var withCells = TableCellEndRegex().Replace(html, " — ");
        var withBreaks = BlockBreakRegex().Replace(withCells, "\n");
        var stripped = TagRegex().Replace(withBreaks, " ");
        var decoded = WebUtility.HtmlDecode(stripped).Replace('\u00A0', ' ');

        var lines = decoded
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => SpacesRegex().Replace(l, " ").Trim().TrimEnd('—').Trim())
            .Where(l => l.Length > 0);

        return string.Join("\n", lines);
    }

    private static string CleanInline(string html) =>
        SpacesRegex().Replace(WebUtility.HtmlDecode(TagRegex().Replace(html, " ")), " ").Trim();

    [GeneratedRegex(@"<title[^>]*>(?<t>[\s\S]*?)</title>", RegexOptions.IgnoreCase)]
    private static partial Regex TitleTagRegex();

    [GeneratedRegex(@"<(?:article|main)\b[^>]*>(?<body>[\s\S]*?)</(?:article|main)>", RegexOptions.IgnoreCase)]
    private static partial Regex MainOrArticleRegex();

    [GeneratedRegex(@"<(?:script|style|nav|footer|aside|header|noscript|svg|form)\b[^>]*>[\s\S]*?</(?:script|style|nav|footer|aside|header|noscript|svg|form)>", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseBlockRegex();

    [GeneratedRegex(@"<h[23]\b[^>]*>(?<text>[\s\S]*?)</h[23]>", RegexOptions.IgnoreCase)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"<a\b[^>]*href=""(?<href>[^""]+)""[^>]*>(?<label>[\s\S]{0,160}?)</a>", RegexOptions.IgnoreCase)]
    private static partial Regex AnchorHrefRegex();

    [GeneratedRegex(@"</td>\s*", RegexOptions.IgnoreCase)]
    private static partial Regex TableCellEndRegex();

    [GeneratedRegex(@"</?(?:p|div|li|br|tr|h[1-6]|dt|dd|blockquote)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockBreakRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"[ \t\r]+")]
    private static partial Regex SpacesRegex();
}
