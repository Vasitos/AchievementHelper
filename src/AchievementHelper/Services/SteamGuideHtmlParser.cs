using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AchievementHelper.Localization;

namespace AchievementHelper.Services;

public sealed record SteamGuideSearchResult(string PublishedFileId, string Title, string Url);

public sealed record SteamGuideSection(string SectionId, string Title, string DescriptionHtml, string CleanText);

public sealed record ParsedGuideDetail(string GuideId, string Title, string BaseUrl, List<SteamGuideSection> Sections);

public sealed record ExtractedGuideExcerpt(
    string GuideTitle,
    string SectionTitle,
    string ExcerptText,
    string SourceUrl,
    int MatchScore,
    List<string>? ImageUrls = null);

/// <summary>
/// Pure HTML parser for Steam Community Guide search results and guide detail sections.
/// </summary>
public static partial class SteamGuideHtmlParser
{
    [GeneratedRegex(@"<a\b[^>]*href\s*=\s*[""'](?<url>https?://steamcommunity\.com/sharedfiles/filedetails/\?id=(?<id>\d+)[^""']*)[""'][^>]*>(?<body>.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex GuideLinkRegex();

    [GeneratedRegex(@"<div\b[^>]*class\s*=\s*[""'][^""']*workshopItemTitle[^""']*[""'][^>]*>(?<title>.*?)</div>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex WorkshopTitleRegex();

    [GeneratedRegex(@"<div\b(?:[^>]*?\bid\s*=\s*[""'](?<id>[^""']*)[""'])?[^>]*?\bclass\s*=\s*[""'][^""']*\bsubSection\b[^""']*[""'][^>]*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SubSectionOpenRegex();

    [GeneratedRegex(@"<div\b[^>]*class\s*=\s*[""'][^""']*\bsubSectionTitle\b[^""']*[""'][^>]*>(?<title>.*?)</div>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SubSectionTitleRegex();

    [GeneratedRegex(@"<div\b[^>]*class\s*=\s*[""'][^""']*\bsubSectionDesc\b[^""']*[""'][^>]*>(?<desc>.*?)(?=<div\b[^>]*class\s*=\s*[""'][^""']*(?:\bsubSection\b|\bguide_ratings\b|\bcomments\b)|\z)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SubSectionDescRegex();

    [GeneratedRegex(@"<(?:br\s*/?|/p|/div|/li|/tr|/h[1-6])>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockBreakRegex();

    [GeneratedRegex(@"<li\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItemStartRegex();

    [GeneratedRegex(@"<script\b[^>]*>.*?</script>|<style\b[^>]*>.*?</style>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ScriptStyleRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex AnyHtmlTagRegex();

    [GeneratedRegex(@"[ \t]+")]
    private static partial Regex HorizontalWhitespaceRegex();

    [GeneratedRegex(@"<img\b[^>]*\bsrc\s*=\s*[""'](?<src>https?://[^""']+)[""'][^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ImgSrcRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex MultipleNewlinesRegex();

    public static List<SteamGuideSearchResult> ParseGuideSearchResults(string html)
    {
        var results = new List<SteamGuideSearchResult>();
        if (string.IsNullOrWhiteSpace(html))
            return results;

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in GuideLinkRegex().Matches(html))
        {
            var id = match.Groups["id"].Value;
            if (string.IsNullOrWhiteSpace(id) || !seenIds.Add(id))
                continue;

            var body = match.Groups["body"].Value;
            var titleMatch = WorkshopTitleRegex().Match(body);
            var rawTitle = titleMatch.Success ? titleMatch.Groups["title"].Value : body;
            var cleanTitle = CleanHtmlToSingleLine(rawTitle);

            if (string.IsNullOrWhiteSpace(cleanTitle) || cleanTitle.Length < 3)
            {
                // Sometimes the title div sits slightly outside or inside adjacent markup; check next 350 chars
                int lookaheadStart = Math.Min(html.Length, match.Index);
                int lookaheadLen = Math.Min(500, html.Length - lookaheadStart);
                var snippet = html.Substring(lookaheadStart, lookaheadLen);
                var nearbyTitle = WorkshopTitleRegex().Match(snippet);
                if (nearbyTitle.Success)
                    cleanTitle = CleanHtmlToSingleLine(nearbyTitle.Groups["title"].Value);
            }

            if (string.IsNullOrWhiteSpace(cleanTitle))
                cleanTitle = L.T("Guía de Steam #{0}", id);

            results.Add(new SteamGuideSearchResult(
                id,
                cleanTitle,
                $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}"));
        }

        return results;
    }

    public static ParsedGuideDetail ParseGuideDetailSections(string html, string guideUrl)
    {
        var guideIdMatch = Regex.Match(guideUrl, @"[?&]id=(\d+)");
        var guideId = guideIdMatch.Success ? guideIdMatch.Groups[1].Value : string.Empty;
        var baseUrl = string.IsNullOrEmpty(guideId)
            ? guideUrl
            : $"https://steamcommunity.com/sharedfiles/filedetails/?id={guideId}";

        var titleMatch = WorkshopTitleRegex().Match(html ?? string.Empty);
        var guideTitle = titleMatch.Success ? CleanHtmlToSingleLine(titleMatch.Groups["title"].Value) : L.T("Guía #{0}", guideId);

        var sections = new List<SteamGuideSection>();
        if (string.IsNullOrWhiteSpace(html))
            return new ParsedGuideDetail(guideId, guideTitle, baseUrl, sections);

        var openMatches = SubSectionOpenRegex().Matches(html);
        for (int i = 0; i < openMatches.Count; i++)
        {
            int start = openMatches[i].Index;
            int end = (i + 1 < openMatches.Count) ? openMatches[i + 1].Index : html.Length;
            var block = html.Substring(start, end - start);

            var sectionId = openMatches[i].Groups["id"].Value.Trim();
            var secTitleMatch = SubSectionTitleRegex().Match(block);
            var secTitle = secTitleMatch.Success ? CleanHtmlToSingleLine(secTitleMatch.Groups["title"].Value) : string.Empty;

            var secDescMatch = SubSectionDescRegex().Match(block);
            var rawDesc = secDescMatch.Success ? secDescMatch.Groups["desc"].Value : string.Empty;
            var cleanDesc = CleanHtmlToReadableText(rawDesc);

            if (!string.IsNullOrWhiteSpace(secTitle) || !string.IsNullOrWhiteSpace(cleanDesc))
                sections.Add(new SteamGuideSection(sectionId, secTitle, rawDesc, cleanDesc));
        }

        return new ParsedGuideDetail(guideId, guideTitle, baseUrl, sections);
    }

    public static List<ExtractedGuideExcerpt> FindAchievementExcerptsInGuide(
        ParsedGuideDetail guide,
        IReadOnlyList<string> candidateNames)
    {
        var excerpts = new List<ExtractedGuideExcerpt>();
        if (guide.Sections.Count == 0 || candidateNames.Count == 0)
            return excerpts;

        var normalizedCandidates = candidateNames
            .Where(n => !string.IsNullOrWhiteSpace(n) && n.Trim().Length >= 2)
            .Select(n => (Raw: n.Trim(), Norm: NormalizeForSearch(n)))
            .Where(x => x.Norm.Length > 0)
            .DistinctBy(x => x.Norm)
            .ToList();

        if (normalizedCandidates.Count == 0)
            return excerpts;

        foreach (var section in guide.Sections)
        {
            if (string.IsNullOrWhiteSpace(section.CleanText))
                continue;

            var sectionUrl = string.IsNullOrWhiteSpace(section.SectionId)
                ? guide.BaseUrl
                : $"{guide.BaseUrl}#{section.SectionId}";

            var normTitle = NormalizeForSearch(section.Title);

            // 1. Direct section title match
            var titleHit = normalizedCandidates.FirstOrDefault(c =>
                !string.IsNullOrEmpty(normTitle) &&
                (normTitle.Equals(c.Norm, StringComparison.Ordinal) ||
                 ContainsWords(normTitle, c.Norm)));

            if (!string.IsNullOrEmpty(titleHit.Norm))
            {
                int score = normTitle.Equals(titleHit.Norm, StringComparison.Ordinal) ? 100 : 85;
                var text = TruncateCleanly(section.CleanText, 900);
                if (text.Length >= 15)
                {
                    excerpts.Add(new ExtractedGuideExcerpt(
                        guide.Title,
                        string.IsNullOrWhiteSpace(section.Title) ? titleHit.Raw : section.Title,
                        text,
                        sectionUrl,
                        score,
                        ExtractImageUrls(section.DescriptionHtml)));
                    continue;
                }
            }

            // 2. Inline achievement block inside a larger section (common in 100% guides)
            var lines = section.CleanText
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrEmpty(l))
                .ToList();

            for (int idx = 0; idx < lines.Count; idx++)
            {
                var normLine = NormalizeForSearch(lines[idx]);
                if (string.IsNullOrEmpty(normLine))
                    continue;

                bool matchedLine = normalizedCandidates.Any(c =>
                    normLine.Equals(c.Norm, StringComparison.Ordinal) ||
                    (lines[idx].Length <= 110 && ContainsWords(normLine, c.Norm)));

                if (!matchedLine)
                    continue;

                var blockBuilder = new StringBuilder();
                blockBuilder.AppendLine(lines[idx]);

                int addedLines = 0;
                for (int next = idx + 1; next < lines.Count && addedLines < 8; next++)
                {
                    var candidateLine = lines[next];
                    if (LooksLikeNewAchievementHeader(candidateLine) && addedLines >= 1)
                        break;

                    if (blockBuilder.Length + candidateLine.Length > 720)
                        break;

                    blockBuilder.AppendLine(candidateLine);
                    addedLines++;
                }

                var snippet = blockBuilder.ToString().Trim();
                if (snippet.Length >= 25 && addedLines >= 1)
                {
                    excerpts.Add(new ExtractedGuideExcerpt(
                        guide.Title,
                        string.IsNullOrWhiteSpace(section.Title) ? L.T("Sección de guía") : section.Title,
                        snippet,
                        sectionUrl,
                        65,
                        ExtractImageUrls(section.DescriptionHtml)));
                    break; // One best match per section
                }
            }
        }

        return excerpts
            .OrderByDescending(e => e.MatchScore)
            .ThenByDescending(e => e.ExcerptText.Length)
            .ToList();
    }

    public static List<string> ExtractImageUrls(string html)
    {
        var urls = new List<string>();
        if (string.IsNullOrWhiteSpace(html))
            return urls;

        foreach (Match m in ImgSrcRegex().Matches(html))
        {
            var src = WebUtility.HtmlDecode(m.Groups["src"].Value.Trim());
            if (src.Contains("emoticon", StringComparison.OrdinalIgnoreCase) ||
                src.Contains("spacer", StringComparison.OrdinalIgnoreCase) ||
                src.Contains("economy/emoticon", StringComparison.OrdinalIgnoreCase))
                continue;

            if (Uri.TryCreate(src, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
                !urls.Contains(src, StringComparer.OrdinalIgnoreCase))
            {
                urls.Add(src);
                if (urls.Count >= 6)
                    break;
            }
        }

        return urls;
    }

    public static string CleanHtmlToReadableText(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return string.Empty;

        var text = ScriptStyleRegex().Replace(html, string.Empty);
        text = ListItemStartRegex().Replace(text, "\n• ");
        text = BlockBreakRegex().Replace(text, "\n");
        text = AnyHtmlTagRegex().Replace(text, " ");
        text = WebUtility.HtmlDecode(text);
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        text = HorizontalWhitespaceRegex().Replace(text, " ");
        text = Regex.Replace(text, @"\n +", "\n");
        text = Regex.Replace(text, @" +\n", "\n");
        text = MultipleNewlinesRegex().Replace(text, "\n\n");
        return text.Trim();
    }

    public static string CleanHtmlToSingleLine(string html)
    {
        var text = CleanHtmlToReadableText(html);
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    public static string NormalizeForSearch(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var decomposed = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (char ch in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark)
                continue;

            if (char.IsLetterOrDigit(ch))
                sb.Append(char.ToLowerInvariant(ch));
            else if (ch is not ('\'' or '’' or '‘' or '`' or '´'))
                sb.Append(' '); // "1.Oro" is two words, but "Don't" and "Dont" are the same one.
        }

        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>Finds complete words in normalized texts: "oro" is in "conseguir oro", but not in "tesoro".</summary>
    private static bool ContainsWords(string text, string words)
    {
        for (int at = text.IndexOf(words, StringComparison.Ordinal); at >= 0; at = text.IndexOf(words, at + 1, StringComparison.Ordinal))
        {
            int end = at + words.Length;
            if ((at == 0 || IsWordLimit(text[at - 1], words[0])) && (end == text.Length || IsWordLimit(words[^1], text[end])))
                return true;
        }
        return false;

        // Japanese and other Asian languages do not separate their words with spaces.
        static bool IsWordLimit(char left, char right) => left == ' ' || right == ' ' || left >= '\u1100' || right >= '\u1100';
    }

    private static bool LooksLikeNewAchievementHeader(string line)
    {
        if (line.Length > 85)
            return false;
        if (line.StartsWith("•", StringComparison.Ordinal) || line.StartsWith("-", StringComparison.Ordinal))
            return false;
        // Short title-like line without ending sentence period often indicates next achievement entry
        return !line.EndsWith('.') && line.Split(' ').Length <= 7;
    }

    private static string TruncateCleanly(string text, int maxLength)
    {
        if (text.Length <= maxLength)
            return text;

        int cut = text.LastIndexOf('\n', maxLength);
        if (cut < maxLength / 2)
            cut = text.LastIndexOf('.', maxLength);
        if (cut < maxLength / 2)
            cut = maxLength;

        return text[..cut].TrimEnd() + "...";
    }
}
