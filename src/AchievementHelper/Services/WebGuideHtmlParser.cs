using System.Net;
using System.Text.RegularExpressions;

namespace AchievementHelper.Services;

/// <summary>
/// Pure HTML parser that extracts zone-grouped readable sections from public web/wiki collectible guides
/// (such as PowerPyx, Fandom, IGN, Game8, StrategyWiki) without external dependencies.
/// </summary>
public static partial class WebGuideHtmlParser
{
    public static List<ChecklistSourceSection> ExtractSections(string html, string pageUrl, string fallbackTitle = "")
    {
        var sections = new List<ChecklistSourceSection>();
        if (string.IsNullOrWhiteSpace(html) || string.IsNullOrWhiteSpace(pageUrl))
            return sections;

        var titleMatch = TitleTagRegex().Match(html);
        var pageTitle = titleMatch.Success
            ? CleanInline(titleMatch.Groups["t"].Value)
            : fallbackTitle;

        // Keep <main> or <article> when present so navigation/sidebars don't pollute collectible lists.
        var articleMatch = MainOrArticleRegex().Match(html);
        var body = articleMatch.Success ? articleMatch.Groups["body"].Value : html;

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

            // If the heading itself is an item (e.g. "<h3>Chirper #1 - Welcome</h3>"), prepend it to the text
            // so StructuredChecklistExtractor captures both the item name and its description paragraph!
            var combinedText = $"{heading}\n{chunkText}";
            sections.Add(new ChecklistSourceSection(pageTitle, heading, pageUrl, combinedText, IsDedicatedGuide: true));
        }

        return sections;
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

    [GeneratedRegex(@"</td>\s*", RegexOptions.IgnoreCase)]
    private static partial Regex TableCellEndRegex();

    [GeneratedRegex(@"</?(?:p|div|li|br|tr|h[1-6]|dt|dd|blockquote)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockBreakRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"[ \t\r]+")]
    private static partial Regex SpacesRegex();
}
