using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AchievementHelper.Localization;
using AchievementHelper.Models;

namespace AchievementHelper.Services;

/// <summary>
/// Full, untruncated section of a Steam Community Guide or web page harvested for checklist extraction.
/// </summary>
public sealed record ChecklistSourceSection(
    string GuideTitle,
    string SectionTitle,
    string SectionUrl,
    string FullText,
    bool IsDedicatedGuide = false);

/// <summary>
/// Deeply harvested guide sections and reference links (full guides, wikis, interactive maps, videos) for an achievement.
/// </summary>
public sealed record ChecklistSourceBundle(List<ChecklistSourceSection> Sections, List<GuideSourceLink> ReferenceLinks);

/// <summary>
/// Tells the extractor and AI prompt which collectible/achievement to keep and which sibling categories to exclude.
/// </summary>
public sealed record ChecklistExtractionContext(
    IReadOnlyList<string> TargetTerms,
    IReadOnlyList<string> ExcludedTerms,
    string PrimarySubject,
    int? ExpectedCount = null);

/// <summary>
/// Parses the JSON checklist returned by the AI, discards items citing URLs outside the guide's sources,
/// and recovers complete items even when a long AI response is truncated mid-JSON.
/// </summary>
public static partial class ChecklistParser
{
    public static List<ChecklistItem>? Parse(string? aiResponse, IReadOnlyCollection<string> allowedSourceUrls)
    {
        if (string.IsNullOrWhiteSpace(aiResponse) || allowedSourceUrls.Count == 0)
            return null;

        var allowed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var url in allowedSourceUrls)
        {
            var trimmed = url?.Trim();
            if (!string.IsNullOrEmpty(trimmed))
                allowed.TryAdd(trimmed, trimmed);
        }

        if (allowed.Count == 0)
            return null;

        var json = ExtractJsonObject(aiResponse);
        if (json is not null)
        {
            var parsed = TryParseDocument(json, allowed);
            if (parsed is { Count: > 0 })
                return parsed;
        }

        // Fallback: recover any complete JSON item objects if the model hit max_tokens mid-array.
        var recovered = RecoverTruncatedItems(aiResponse, allowed);
        return recovered.Count > 0 ? recovered : null;
    }

    private static List<ChecklistItem>? TryParseDocument(string json, Dictionary<string, string> allowed)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("items", out var itemsElement) ||
                itemsElement.ValueKind != JsonValueKind.Array)
                return null;

            var items = new List<ChecklistItem>();
            foreach (var entry in itemsElement.EnumerateArray())
            {
                if (TryBuildItem(entry, allowed) is { } item)
                    items.Add(item);
            }

            return items.Count > 0 ? items : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<ChecklistItem> RecoverTruncatedItems(string response, Dictionary<string, string> allowed)
    {
        var items = new List<ChecklistItem>();
        foreach (Match m in ObjectRegex().Matches(response))
        {
            try
            {
                using var doc = JsonDocument.Parse(m.Value);
                if (TryBuildItem(doc.RootElement, allowed) is { } item)
                    items.Add(item);
            }
            catch (JsonException)
            {
                // Ignore incomplete or malformed fragments.
            }
        }

        return items;
    }

    private static ChecklistItem? TryBuildItem(JsonElement entry, Dictionary<string, string> allowed)
    {
        if (entry.ValueKind != JsonValueKind.Object)
            return null;

        var name = ReadString(entry, "name");
        var area = ReadString(entry, "area");
        var hint = ReadString(entry, "hint");
        var sourceUrl = ReadString(entry, "sourceUrl");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(sourceUrl))
            return null;
        if (!allowed.TryGetValue(sourceUrl.Trim(), out var canonicalUrl))
            return null;

        return new ChecklistItem
        {
            Name = name.Trim(),
            Area = area.Trim(),
            Hint = hint.Trim(),
            SourceUrl = canonicalUrl
        };
    }

    private static string? ExtractJsonObject(string response)
    {
        var fenced = CodeFenceRegex().Match(response);
        var candidate = fenced.Success ? fenced.Groups["body"].Value.Trim() : response.Trim();

        var firstBrace = candidate.IndexOf('{');
        var lastBrace = candidate.LastIndexOf('}');
        if (firstBrace < 0 || lastBrace <= firstBrace)
            return null;

        return candidate[firstBrace..(lastBrace + 1)];
    }

    private static string ReadString(JsonElement obj, string propertyName)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                return prop.Value.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    [GeneratedRegex(@"```(?:json)?\s*(?<body>[\s\S]*?)\s*```", RegexOptions.IgnoreCase)]
    private static partial Regex CodeFenceRegex();

    [GeneratedRegex(@"\{[^{}]*""name""[^{}]*""sourceUrl""[^{}]*\}", RegexOptions.IgnoreCase)]
    private static partial Regex ObjectRegex();
}

/// <summary>
/// Deterministic extractor for large structured collectible guides (e.g. 72 Chirpers, 122 Audio Diaries, 243 Riddler Trophies).
/// Filters out mixed-guide TOC summaries and sibling collectible categories, and enriches generic item names with their zone.
/// </summary>
public static partial class StructuredChecklistExtractor
{
    private const int MaxExtractedItems = 500;

    private static readonly HashSet<string> BoilerplateTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "introduction", "introducción", "intro", "overview", "roadmap", "road map",
        "table of contents", "contents", "index", "índice", "summary", "resumen",
        "credits", "créditos", "changelog", "updates", "thanks", "gracias",
        "before you start", "antes de empezar", "about", "acerca de", "general info", "notes"
    };

    public static bool IsBoilerplateSectionTitle(string? title)
    {
        var clean = CleanAreaTitle(title);
        return clean.Length == 0 || BoilerplateTitles.Contains(clean);
    }

    public static List<ChecklistItem> Extract(
        IReadOnlyList<ChecklistSourceSection> sections,
        ChecklistExtractionContext? context = null)
    {
        var items = new List<ChecklistItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Group sections by guide URL (base URL without #fragment) so we can pick the single cleanest/most complete guide
        // instead of mixing an 8-item DLC guide with a 72-item main-game guide!
        var groups = sections
            .Where(s => !string.IsNullOrWhiteSpace(s.SectionUrl) && !string.IsNullOrWhiteSpace(s.FullText))
            .GroupBy(s => StripFragment(s.SectionUrl), StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (groups.Count > 1)
        {
            var candidates = new List<(List<ChecklistItem> Items, bool IsDedicated, int Score)>();
            foreach (var group in groups)
            {
                var candidate = ExtractFromSections(group.ToList(), context);
                if (candidate.Count == 0)
                    continue;
                var isDedicated = group.Any(s => s.IsDedicatedGuide);
                var score = ScoreCandidateList(candidate, isDedicated, context?.ExpectedCount);
                candidates.Add((candidate, isDedicated, score));
            }

            if (candidates.Count > 0)
            {
                candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
                var best = candidates[0];
                // If the best single guide is incomplete (or guides are split into parts/zones), fuse complementary numbered items across guides!
                var fused = FuseComplementaryGuides(candidates, context?.ExpectedCount);
                var chosen = fused.Count > best.Items.Count ? fused : best.Items;
                return SortNumericallyIfSequential(chosen);
            }
        }

        return SortNumericallyIfSequential(ExtractFromSections(sections, context));
    }

    /// <summary>
    /// Fuses complementary guides (e.g. Part 1/Part 2/Part 3 or Steam + Wiki) by item number (#1..#72),
    /// keeping the richest description and exact SourceUrl for each number without exceeding the expected count.
    /// </summary>
    public static List<ChecklistItem> FuseComplementaryGuides(
        IReadOnlyList<(List<ChecklistItem> Items, bool IsDedicated, int Score)> candidates,
        int? expectedCount)
    {
        if (candidates.Count == 0)
            return [];

        var best = candidates[0].Items;
        if (expectedCount is int exp && best.Count >= exp)
            return best;

        var byNumber = new Dictionary<int, (ChecklistItem Item, int Quality)>();
        var unnumbered = new List<ChecklistItem>();
        var seenUnnumbered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (list, isDedicated, _) in candidates)
        {
            foreach (var item in list)
            {
                var num = ExtractLeadingNumber(item.Name);
                if (num is int n && (expectedCount is null || (n >= 1 && n <= expectedCount.Value)))
                {
                    var quality = (isDedicated ? 200 : 0) + item.Name.Length + item.Hint.Length + (item.HasArea ? 40 : 0);
                    if (!byNumber.TryGetValue(n, out var existing) || quality > existing.Quality)
                        byNumber[n] = (item, quality);
                }
                else if (seenUnnumbered.Add($"{item.Area}|{item.Name}"))
                {
                    unnumbered.Add(item);
                }
            }
        }

        if (byNumber.Count > best.Count)
            return byNumber.OrderBy(kv => kv.Key).Select(kv => kv.Value.Item).ToList();

        // Also combine multi-part dedicated zone guides whose items have distinct areas/names (e.g. IGN zone sub-pages).
        var dedicatedLists = candidates.Where(c => c.IsDedicated).Select(c => c.Items).ToList();
        if (dedicatedLists.Count > 1)
        {
            var merged = new List<ChecklistItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var list in dedicatedLists)
            {
                foreach (var item in list)
                {
                    if (seen.Add($"{item.Area}|{item.Name}"))
                        merged.Add(item);
                }
            }

            if (merged.Count > best.Count && (expectedCount is null || merged.Count <= (int)(expectedCount.Value * 1.25)))
                return merged;
        }

        return best;
    }

    private static int ScoreCandidateList(List<ChecklistItem> candidate, bool isDedicated, int? expectedCount)
    {
        var score = isDedicated ? 200 : 0;
        if (expectedCount is int exp)
        {
            // Reward lists close to the expected count (e.g. 72/72 beats 8/72 or 158/72).
            var diff = Math.Abs(candidate.Count - exp);
            score += Math.Max(0, 500 - diff * 8);
            if (candidate.Count >= (int)(exp * 0.85) && candidate.Count <= (int)(exp * 1.15))
                score += 300;
        }
        else
        {
            score += Math.Min(candidate.Count, 200) * 5;
        }

        // Bonus for clean distinct sequential numbering (#1, #2, #3...).
        var distinctNums = candidate
            .Select(i => ExtractLeadingNumber(i.Name))
            .Where(n => n.HasValue)
            .Select(n => n!.Value)
            .Distinct()
            .Count();
        score += distinctNums * 3;
        return score;
    }

    private static List<ChecklistItem> SortNumericallyIfSequential(List<ChecklistItem> items)
    {
        if (items.Count < 3)
            return items;

        var numbered = items.Select((item, idx) => (Item: item, Num: ExtractLeadingNumber(item.Name), Idx: idx)).ToList();
        var validNums = numbered.Where(x => x.Num.HasValue).Select(x => x.Num!.Value).ToList();
        // Only sort numerically when numbers are mostly unique (i.e. global #1..#72, not per-zone #1..#5 repeated).
        if (validNums.Count >= items.Count * 0.8 && validNums.Distinct().Count() >= validNums.Count * 0.85)
        {
            return numbered
                .OrderBy(x => x.Num ?? int.MaxValue)
                .ThenBy(x => x.Idx)
                .Select(x => x.Item)
                .ToList();
        }

        return items;
    }

    private static int? ExtractLeadingNumber(string name)
    {
        var m = LeadingHashNumberRegex().Match(name ?? string.Empty);
        return m.Success && int.TryParse(m.Groups["n"].Value, out var n) ? n : null;
    }

    private static string StripFragment(string url)
    {
        var hash = url.IndexOf('#');
        return hash >= 0 ? url[..hash] : url;
    }

    private static List<ChecklistItem> ExtractFromSections(
        IReadOnlyList<ChecklistSourceSection> sections,
        ChecklistExtractionContext? context)
    {
        var items = new List<ChecklistItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var effectiveSections = sections.Any(s => s.IsDedicatedGuide)
            ? sections.Where(s => s.IsDedicatedGuide).ToList()
            : sections.ToList();

        // Pattern 1: numbered or subject-prefixed items inside sections (e.g. "#1 - Name", "Chirper #1/72 - Name", "Audio Diary #12: Name").
        foreach (var section in effectiveSections)
        {
            if (string.IsNullOrWhiteSpace(section.FullText) || string.IsNullOrWhiteSpace(section.SectionUrl))
                continue;
            if (IsBoilerplateSectionTitle(section.SectionTitle) && !string.IsNullOrWhiteSpace(section.SectionTitle))
                continue;

            var area = CleanAreaTitle(section.SectionTitle);
            var sectionTargetsAchievement = section.IsDedicatedGuide
                || context is null
                || MatchesAny(section.SectionTitle, context.TargetTerms);
            var inTargetSubSection = sectionTargetsAchievement;
            var inExcludedSubSection = false;

            var lines = section.FullText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (int i = 0; i < lines.Length && items.Count < MaxExtractedItems; i++)
            {
                var line = lines[i];
                var match = MatchItemLine(line);

                if (match is null)
                {
                    // Track sub-category headings inside mixed walkthrough sections (e.g. "Chirpers:" vs "Necromancers:").
                    if (!section.IsDedicatedGuide && context is not null && line.Length <= 80)
                    {
                        if (MatchesAny(line, context.TargetTerms))
                        {
                            inTargetSubSection = true;
                            inExcludedSubSection = false;
                        }
                        else if (MatchesAny(line, context.ExcludedTerms))
                        {
                            inTargetSubSection = false;
                            inExcludedSubSection = true;
                        }
                    }

                    continue;
                }

                var (number, rest) = match.Value;
                if (rest.Length < 2)
                    continue;

                var nextLine = i + 1 < lines.Length && MatchItemLine(lines[i + 1]) is null ? lines[i + 1] : string.Empty;

                // Reject table-of-contents / category summary rows like "1. Story Related\n(19)" or "2. Burning Ears\n7/72".
                if (IsCategorySummaryLine(rest, nextLine))
                {
                    if (CountOnlyLineRegex().IsMatch(nextLine))
                        i++;
                    continue;
                }

                var (rawName, hint) = SplitNameAndHint(rest);
                if (string.IsNullOrEmpty(hint) && nextLine.Length is >= 8 and <= 240 && !LooksLikeSubHeading(nextLine, context))
                {
                    hint = nextLine;
                    i++;
                }

                // In mixed guides, enforce strict target filtering so sibling collectibles (Necromancers, Weapons, etc.) never leak in.
                if (!section.IsDedicatedGuide && context is not null)
                {
                    var combined = $"{rawName} {hint}";
                    var matchesTarget = MatchesAny(combined, context.TargetTerms);
                    var matchesExcluded = MatchesAny(rawName, context.ExcludedTerms);

                    if (inExcludedSubSection && !matchesTarget)
                        continue;
                    if (matchesExcluded && !matchesTarget)
                        continue;
                    if (!inTargetSubSection && !matchesTarget)
                        continue;
                }

                // Avoid repeating the item's own heading as Area when WebGuideHtmlParser emitted an item-level <h3>.
                var itemArea = MatchItemLine(area) is not null ? string.Empty : area;
                var displayName = BuildDescriptiveName(number, rawName, itemArea, hint, context);
                var dedupeKey = $"{itemArea}|{displayName}";
                if (seen.Add(dedupeKey))
                {
                    items.Add(new ChecklistItem
                    {
                        Name = displayName,
                        Area = itemArea,
                        Hint = Truncate(hint, 220),
                        SourceUrl = section.SectionUrl
                    });
                }
            }
        }

        // Pattern 2: one-section-per-item guides (e.g. a dedicated Steam guide with 20+ sections titled "#1 ...", "Chirper 1: ...").
        if (items.Count < 3)
        {
            var numberedSections = effectiveSections
                .Where(s => !string.IsNullOrWhiteSpace(s.SectionTitle)
                            && !string.IsNullOrWhiteSpace(s.SectionUrl)
                            && !IsBoilerplateSectionTitle(s.SectionTitle)
                            && NumberedSectionTitleRegex().IsMatch(s.SectionTitle)
                            && (s.IsDedicatedGuide || context is null || MatchesAny(s.SectionTitle, context.TargetTerms) || !MatchesAny(s.SectionTitle, context.ExcludedTerms)))
                .ToList();

            if (numberedSections.Count >= 3)
            {
                items.Clear();
                seen.Clear();
                foreach (var section in numberedSections.Take(MaxExtractedItems))
                {
                    var name = CleanAreaTitle(section.SectionTitle);
                    if (!seen.Add(name))
                        continue;

                    var firstLine = section.FullText
                        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .FirstOrDefault() ?? string.Empty;

                    items.Add(new ChecklistItem
                    {
                        Name = name,
                        Area = string.Empty,
                        Hint = Truncate(firstLine, 220),
                        SourceUrl = section.SectionUrl
                    });
                }
            }
        }

        // Pattern 3: bulleted lists in dedicated guides (e.g. "• Document Name — Location" or "- Name: Location").
        if (items.Count < 3)
        {
            var bulletIndex = 0;
            foreach (var section in effectiveSections.Where(s => s.IsDedicatedGuide))
            {
                if (string.IsNullOrWhiteSpace(section.FullText) || string.IsNullOrWhiteSpace(section.SectionUrl))
                    continue;
                if (IsBoilerplateSectionTitle(section.SectionTitle) && !string.IsNullOrWhiteSpace(section.SectionTitle))
                    continue;

                var area = CleanAreaTitle(section.SectionTitle);
                var lines = section.FullText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                foreach (var line in lines)
                {
                    if (items.Count >= MaxExtractedItems)
                        break;
                    var bm = BulletItemRegex().Match(line);
                    if (!bm.Success)
                        continue;

                    var rest = bm.Groups["rest"].Value.Trim();
                    if (rest.Length < 4 || IsCategorySummaryLine(rest, string.Empty))
                        continue;

                    var (rawName, hint) = SplitNameAndHint(rest);
                    bulletIndex++;
                    var displayName = BuildDescriptiveName(bulletIndex.ToString(), rawName, area, hint, context);
                    if (seen.Add($"{area}|{displayName}"))
                    {
                        items.Add(new ChecklistItem
                        {
                            Name = displayName,
                            Area = area,
                            Hint = Truncate(hint, 220),
                            SourceUrl = section.SectionUrl
                        });
                    }
                }
            }
        }

        return items;
    }

    private static bool IsCategorySummaryLine(string rest, string nextLine)
    {
        // Lines whose body ends with a standalone count like "(19)" or "7/72", or whose next line is just "(19)" / "7/72".
        if (TrailingCountSummaryRegex().IsMatch(rest))
            return true;
        if (rest.Length <= 45 && CountOnlyLineRegex().IsMatch(nextLine))
            return true;
        return false;
    }

    private static bool LooksLikeSubHeading(string line, ChecklistExtractionContext? context)
    {
        if (line.Length > 60)
            return false;
        if (line.EndsWith(':'))
            return true;
        return context is not null && (MatchesAny(line, context.TargetTerms) || MatchesAny(line, context.ExcludedTerms));
    }

    private static string BuildDescriptiveName(
        string number,
        string rawName,
        string area,
        string hint,
        ChecklistExtractionContext? context)
    {
        var name = rawName.Trim().TrimEnd(':', '-', '—', '–');
        var isGeneric = string.IsNullOrWhiteSpace(name)
            || (context is not null && context.TargetTerms.Any(t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase)));

        if (!isGeneric)
            return $"#{number} — {name}";

        var subject = !string.IsNullOrWhiteSpace(context?.PrimarySubject) ? context.PrimarySubject : name;
        if (!string.IsNullOrWhiteSpace(area))
            return string.IsNullOrWhiteSpace(subject) ? $"#{number} — {area}" : $"#{number} — {subject} ({area})";

        if (!string.IsNullOrWhiteSpace(hint))
        {
            var shortHint = Truncate(hint, 48);
            return string.IsNullOrWhiteSpace(subject) ? $"#{number} — {shortHint}" : $"#{number} — {subject}: {shortHint}";
        }

        return string.IsNullOrWhiteSpace(subject) ? $"#{number}" : $"#{number} — {subject}";
    }

    private static bool MatchesAny(string text, IReadOnlyList<string> terms)
    {
        if (string.IsNullOrWhiteSpace(text) || terms.Count == 0)
            return false;

        foreach (var term in terms)
        {
            if (term.Length >= 4 && text.Contains(term, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static (string Name, string Hint) SplitNameAndHint(string text)
    {
        foreach (var sep in new[] { " — ", " – ", " - ", ": " })
        {
            var idx = text.IndexOf(sep, StringComparison.Ordinal);
            if (idx >= 2 && idx <= 90)
                return (text[..idx].Trim(), text[(idx + sep.Length)..].Trim());
        }

        if (text.Length <= 85)
            return (text, string.Empty);

        // Split at the first natural sentence/clause boundary so Name and Hint never repeat the exact same text.
        var breakIdx = text.IndexOfAny(['.', ';'], 18, Math.Min(65, text.Length - 18));
        if (breakIdx > 0 && breakIdx + 2 < text.Length)
            return (text[..breakIdx].Trim(), text[(breakIdx + 1)..].Trim());

        var spaceIdx = text.LastIndexOf(' ', Math.Min(75, text.Length - 1));
        if (spaceIdx >= 25 && spaceIdx + 2 < text.Length)
            return (text[..spaceIdx].Trim() + "…", "…" + text[(spaceIdx + 1)..].Trim());

        return (Truncate(text, 85), string.Empty);
    }

    private static string CleanAreaTitle(string? title) =>
        (title ?? string.Empty).Trim().TrimEnd(':', '-', '—', '–').Trim();

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";

    private static (string Number, string Body)? MatchItemLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;

        var m1 = NumberedItemRegex().Match(line);
        if (m1.Success)
            return (m1.Groups["num"].Value, m1.Groups["rest"].Value.Trim());

        var m2 = PrefixedCollectibleRegex().Match(line);
        if (m2.Success)
            return (m2.Groups["num"].Value, m2.Groups["rest"].Value.Trim());

        return null;
    }

    [GeneratedRegex(@"^(?:[•\*\-–—]\s+)(?<rest>.+)$")]
    private static partial Regex BulletItemRegex();

    [GeneratedRegex(@"^#(?<n>\d{1,3})\b")]
    private static partial Regex LeadingHashNumberRegex();

    [GeneratedRegex(@"^(?:#|No\.?\s*|N°\s*)?(?<num>\d{1,3})(?:/\d{1,3})?(?:\s*[\.\)\-–—:\]]\s+|\s+[-–—]\s+)(?<rest>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex NumberedItemRegex();

    [GeneratedRegex(@"^(?:[A-Za-zÁÉÍÓÚÑáéíóúñ]+(?:\s+[A-Za-zÁÉÍÓÚÑáéíóúñ]+){0,2})\s*(?:#|No\.?\s*|N°\s*)?(?<num>\d{1,3})(?:/\d{1,3})?\s*[:\-–—\.]\s*(?<rest>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex PrefixedCollectibleRegex();

    [GeneratedRegex(@"^(?:#?\d{1,3}[\.\)\-:\s]|.*\b(?:#|no\.?\s*)\d{1,3}\b)", RegexOptions.IgnoreCase)]
    private static partial Regex NumberedSectionTitleRegex();

    [GeneratedRegex(@"^\s*(?:\(\d{1,3}\)|\d{1,3}\s*/\s*\d{1,3})\s*$")]
    private static partial Regex CountOnlyLineRegex();

    [GeneratedRegex(@"(?:\(\d{1,3}\)|\b\d{1,3}\s*/\s*\d{1,3})\s*$")]
    private static partial Regex TrailingCountSummaryRegex();
}

/// <summary>
/// Builds a checklist for collectibles, powers, or multi-step story/decision achievements from deep guide sources.
/// Uses target-filtered deterministic extraction first (no token limit for 72–300+ collectibles) and chunked AI extraction for prose/steps.
/// </summary>
public sealed partial class ChecklistGenerator
{
    private const int MaxBatchChars = 4500;
    private const int MaxAiBatches = 6;

    private static readonly string[] GenericOtherCategories =
    [
        "Story Related", "Collectable", "Collectibles", "Miscellaneous", "Achievements",
        "Weapons", "Blueprints", "Scanners", "Upgrades", "Polygons", "Testing Grounds",
        "Armas", "Planos", "Escáneres", "Mejoras", "Logros", "Historia", "Varios", "Combate"
    ];

    private readonly Func<AppSettings, string, CancellationToken, Task<string?>> _askAi;

    public ChecklistGenerator(AiGuideSummarizer summarizer)
        : this(summarizer.AskAsync)
    {
    }

    public ChecklistGenerator(Func<AppSettings, string, CancellationToken, Task<string?>> askAi)
    {
        _askAi = askAi;
    }

    /// <summary>
    /// Heuristic to recognize collectible-style achievements (kept for tests and hints; UI allows generating checklists on any achievement).
    /// </summary>
    public static bool LooksCollectible(AchievementItem achievement)
    {
        if (achievement.ProgressMax is >= 2)
            return true;

        var text = $"{achievement.DisplayName} {achievement.DisplayNameEnglish} {achievement.Description}";
        if (string.IsNullOrWhiteSpace(text))
            return false;

        return CollectibleKeywordRegex().IsMatch(text) || CollectibleCountRegex().IsMatch(text);
    }

    /// <summary>
    /// Detects the expected item count (e.g. 72 for "Find all 72 Chirpers") from Steam progress or guide/description text.
    /// </summary>
    public static int? DetectExpectedCount(AchievementItem achievement, AchievementGuide? guide = null)
    {
        if (achievement.ProgressMax is >= 2 and <= 500)
            return (int)Math.Round(achievement.ProgressMax.Value);

        var text = $"{achievement.Description}\n{guide?.SummaryText}";
        foreach (Match m in ExpectedCountRegex().Matches(text))
        {
            if (int.TryParse(m.Groups["n"].Value, out var count) && count is >= 2 and <= 500)
                return count;
        }

        return null;
    }

    /// <summary>
    /// Extracts meaningful search terms (like "trinadores", "chirpers", "trophies") from an achievement's description/name
    /// to locate dedicated collectible or walkthrough guides on Steam Community and wikis.
    /// </summary>
    public static List<string> ExtractSubjectKeywords(AchievementItem achievement)
    {
        var keywords = new List<string>();
        var text = $"{achievement.Description} {achievement.DisplayName} {achievement.DisplayNameEnglish}";
        foreach (Match m in SubjectAfterQuantifierRegex().Matches(text))
        {
            var word = m.Groups["subject"].Value.Trim();
            if (word.Length >= 4 && !StopWords.Contains(word))
                keywords.Add(word);
        }

        return keywords.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
    }

    /// <summary>
    /// Builds target and exclusion term lists so mixed 100% guides only emit items for THIS achievement.
    /// </summary>
    public static ChecklistExtractionContext BuildExtractionContext(
        AchievementItem achievement,
        IEnumerable<string>? siblingAchievementNames = null,
        AchievementGuide? guide = null)
    {
        var subjects = ExtractSubjectKeywords(achievement);
        var targets = new List<string>();
        if (!string.IsNullOrWhiteSpace(achievement.DisplayName))
            targets.Add(achievement.DisplayName.Trim());
        if (!string.IsNullOrWhiteSpace(achievement.DisplayNameEnglish))
            targets.Add(achievement.DisplayNameEnglish.Trim());

        foreach (var subject in subjects)
        {
            targets.Add(subject);
            var singular = ToSingular(subject);
            if (!string.IsNullOrWhiteSpace(singular))
                targets.Add(singular);
        }

        var distinctTargets = targets
            .Where(t => t.Length >= 4)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var excluded = new List<string>(GenericOtherCategories);
        if (siblingAchievementNames is not null)
        {
            foreach (var sibling in siblingAchievementNames)
            {
                var trimmed = sibling?.Trim();
                if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length < 4)
                    continue;
                excluded.Add(trimmed);
                // Also exclude the main noun when a sibling is "The Necromancer" -> "Necromancer".
                if (trimmed.StartsWith("The ", StringComparison.OrdinalIgnoreCase) && trimmed.Length >= 8)
                    excluded.Add(trimmed[4..].Trim());
            }
        }

        // Never exclude a term that overlaps with our target achievement!
        var distinctExcluded = excluded
            .Where(e => !distinctTargets.Any(t => t.Contains(e, StringComparison.OrdinalIgnoreCase) || e.Contains(t, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var primarySubject = subjects.FirstOrDefault() is { } s
            ? (ToSingular(s) ?? s)
            : achievement.DisplayName.Trim();

        return new ChecklistExtractionContext(distinctTargets, distinctExcluded, primarySubject, DetectExpectedCount(achievement, guide));
    }

    private static string? ToSingular(string word)
    {
        if (word.EndsWith("es", StringComparison.OrdinalIgnoreCase) && word.Length >= 6)
            return word[..^2];
        if (word.EndsWith('s') && !word.EndsWith("ss", StringComparison.OrdinalIgnoreCase) && word.Length >= 5)
            return word[..^1];
        return null;
    }

    /// <summary>
    /// Generates a checklist from an <see cref="AchievementGuide"/> (backward-compatible entry point).
    /// </summary>
    public Task<CollectibleChecklist?> GenerateAsync(
        int appId,
        AchievementItem achievement,
        AchievementGuide guide,
        AppSettings ai,
        CancellationToken ct = default)
    {
        var rawText = string.IsNullOrWhiteSpace(guide.RawSourceText) ? guide.SummaryText : guide.RawSourceText;
        var primaryUrl = guide.Sources.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Url))?.Url?.Trim() ?? string.Empty;
        var sections = string.IsNullOrWhiteSpace(primaryUrl)
            ? new List<ChecklistSourceSection>()
            : new List<ChecklistSourceSection> { new(achievement.DisplayName, string.Empty, primaryUrl, rawText, IsDedicatedGuide: true) };

        var refs = guide.Sources
            .Concat(guide.FallbackSearchLinks)
            .Where(s => !string.IsNullOrWhiteSpace(s.Url))
            .DistinctBy(s => s.Url, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return GenerateFromBundleAsync(appId, achievement, new ChecklistSourceBundle(sections, refs), ai, ct: ct);
    }

    /// <summary>
    /// Generates a full checklist from deeply harvested guide sections and reference links,
    /// filtered strictly to the target achievement/collectible.
    /// </summary>
    public async Task<CollectibleChecklist?> GenerateFromBundleAsync(
        int appId,
        AchievementItem achievement,
        ChecklistSourceBundle bundle,
        AppSettings ai,
        IEnumerable<string>? siblingAchievementNames = null,
        CancellationToken ct = default)
    {
        var validSections = bundle.Sections
            .Where(s => !string.IsNullOrWhiteSpace(s.SectionUrl) && !string.IsNullOrWhiteSpace(s.FullText))
            .ToList();

        var allowedUrls = validSections
            .Select(s => s.SectionUrl.Trim())
            .Concat(bundle.ReferenceLinks.Select(r => r.Url?.Trim() ?? string.Empty))
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (allowedUrls.Count == 0)
            return null;

        var context = BuildExtractionContext(achievement, siblingAchievementNames);

        // 1. Target-filtered deterministic extraction first: handles 72, 122, 243+ collectibles with zero token limits.
        var structuredItems = StructuredChecklistExtractor.Extract(validSections, context);
        var targetCount = achievement.ProgressMax is >= 2 ? (int)Math.Round(achievement.ProgressMax.Value) : (int?)null;
        var aiEnabled = !string.Equals(ai.AiProvider, AiGuideSummarizer.ProviderNone, StringComparison.OrdinalIgnoreCase);

        if (structuredItems.Count >= 5 || (structuredItems.Count > 0 && !aiEnabled) || (targetCount is int t && structuredItems.Count >= t))
            return BuildChecklist(appId, achievement, structuredItems, bundle.ReferenceLinks, usedAi: false);

        // 2. Chunked AI extraction for prose guides, multi-step story/decision achievements, powers, or unstructured lists.
        if (!aiEnabled)
            return null;

        var aiSections = validSections.Any(s => s.IsDedicatedGuide)
            ? validSections.Where(s => s.IsDedicatedGuide).ToList()
            : validSections.Where(s => !StructuredChecklistExtractor.IsBoilerplateSectionTitle(s.SectionTitle) || string.IsNullOrWhiteSpace(s.SectionTitle)).ToList();

        var aiItems = new List<ChecklistItem>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var batches = BuildBatches(aiSections);

        foreach (var batch in batches.Take(MaxAiBatches))
        {
            ct.ThrowIfCancellationRequested();
            var batchUrls = batch
                .Select(s => s.SectionUrl.Trim())
                .Concat(allowedUrls.Take(5))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var prompt = BuildPrompt(achievement, context, batch, batchUrls, isRetry: false);
            var response = await _askAi(ai, prompt, ct).ConfigureAwait(false);
            var parsed = ChecklistParser.Parse(response, batchUrls);

            if (parsed is null)
            {
                var retryPrompt = BuildPrompt(achievement, context, batch, batchUrls, isRetry: true);
                response = await _askAi(ai, retryPrompt, ct).ConfigureAwait(false);
                parsed = ChecklistParser.Parse(response, batchUrls);
            }

            if (parsed is null)
                continue;

            foreach (var item in parsed)
            {
                var key = $"{item.Area}|{item.Name}";
                if (seenNames.Add(key))
                    aiItems.Add(item);
            }
        }

        if (aiItems.Count > 0)
            return BuildChecklist(appId, achievement, aiItems, bundle.ReferenceLinks, usedAi: true);

        return structuredItems.Count > 0
            ? BuildChecklist(appId, achievement, structuredItems, bundle.ReferenceLinks, usedAi: false)
            : null;
    }

    private static CollectibleChecklist BuildChecklist(
        int appId,
        AchievementItem achievement,
        List<ChecklistItem> items,
        List<GuideSourceLink> referenceLinks,
        bool usedAi)
    {
        int? steamCounter = achievement.ProgressCurrent.HasValue ? (int)Math.Round(achievement.ProgressCurrent.Value) : null;
        int? steamTarget = achievement.ProgressMax.HasValue && achievement.ProgressMax.Value > 0
            ? (int)Math.Round(achievement.ProgressMax.Value)
            : null;

        return new CollectibleChecklist
        {
            AppId = appId,
            AchievementApiName = achievement.ApiName,
            Items = items,
            ReferenceLinks = referenceLinks
                .Where(r => !string.IsNullOrWhiteSpace(r.Url))
                .DistinctBy(r => r.Url, StringComparer.OrdinalIgnoreCase)
                .Take(8)
                .ToList(),
            UsedAi = usedAi,
            GeneratedAt = DateTimeOffset.UtcNow,
            SteamCounter = steamCounter,
            SteamCounterTarget = steamTarget
        };
    }

    private static List<List<ChecklistSourceSection>> BuildBatches(List<ChecklistSourceSection> sections)
    {
        var batches = new List<List<ChecklistSourceSection>>();
        var current = new List<ChecklistSourceSection>();
        var currentChars = 0;

        foreach (var section in sections)
        {
            var textLen = Math.Min(section.FullText.Length, MaxBatchChars);
            if (current.Count > 0 && currentChars + textLen > MaxBatchChars)
            {
                batches.Add(current);
                current = [];
                currentChars = 0;
            }

            current.Add(section with
            {
                FullText = section.FullText.Length <= MaxBatchChars ? section.FullText : section.FullText[..MaxBatchChars]
            });
            currentChars += textLen;
        }

        if (current.Count > 0)
            batches.Add(current);

        return batches;
    }

    private static string BuildPrompt(
        AchievementItem achievement,
        ChecklistExtractionContext context,
        IReadOnlyList<ChecklistSourceSection> batch,
        IReadOnlyList<string> allowedUrls,
        bool isRetry)
    {
        var lang = L.Language switch { L.English => "English", L.Japanese => "Japanese", _ => "Spanish" };
        var sb = new StringBuilder();
        sb.AppendLine($"Extract a checklist in {lang} ONLY for the Steam achievement \"{achievement.DisplayName}\" ({context.PrimarySubject}) using ONLY the guide text provided below.");
        sb.AppendLine("STRICT FILTERING: Include ONLY collectibles, powers, or story/decision steps that belong to THIS achievement.");
        sb.AppendLine("IGNORE all other collectibles, achievements, or categories (such as Story Related, Weapons, Blueprints, Scanners, or other achievements), and IGNORE chapter count summaries like '7/72' or '(19)'.");
        if (context.ExcludedTerms.Count > 0)
            sb.AppendLine($"Explicitly exclude items belonging to: {string.Join(", ", context.ExcludedTerms.Take(12))}.");
        sb.AppendLine("NAMING: Give every item a clear, descriptive 'name' using its specific in-game title or zone (e.g. 'Trinador — Laboratorio de energía'), never a bare number or generic category name.");
        sb.AppendLine("Do NOT invent any item, location, or step that is not in the text.");
        sb.AppendLine("Reply ONLY with a valid JSON object using this exact schema:");
        sb.AppendLine("""{"items":[{"name":"Specific item or zone name","area":"Zone or chapter (optional)","hint":"Brief location or requirement","sourceUrl":"Exact URL from the list"}]}""");
        sb.AppendLine("Every sourceUrl MUST be one of these exact URLs:");
        foreach (var url in allowedUrls)
            sb.AppendLine($"- {url}");

        if (isRetry)
            sb.AppendLine("IMPORTANT: Your previous reply was not valid JSON or used an unlisted URL. Return ONLY valid JSON with no extra text.");

        sb.AppendLine();
        sb.AppendLine($"Achievement: {achievement.DisplayName}");
        if (achievement.HasDifferentEnglishName)
            sb.AppendLine($"English name: {achievement.DisplayNameEnglish}");
        if (!string.IsNullOrWhiteSpace(achievement.Description))
            sb.AppendLine($"Description: {achievement.Description}");
        sb.AppendLine("Guide sections:");
        foreach (var section in batch)
        {
            sb.AppendLine($"--- [{section.SectionTitle}] ({section.SectionUrl}) ---");
            sb.AppendLine(section.FullText);
        }

        return sb.ToString();
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "todos", "todas", "los", "las", "del", "con", "para", "juego", "logro", "modo", "historia", "veces",
        "find", "collect", "obtain", "unlock", "complete", "every", "single", "game", "story", "mode", "times", "with", "from", "into", "your", "that", "this"
    };

    [GeneratedRegex(@"\b(todos|todas|recolecta\w*|colecciona\w*|coleccionables?|diarios?|reliquias?|fragmentos?|tesoros?|secretos?|trinadores?|trofeos?|poderes?|habilidades?|collect\w*|find all|all \d+|journals?|relics?|shards?|logs?|treasures?|secrets?|collectibles?|audio logs?|notes?|documents?|chirpers?|trophies?|powers?)\b|すべて|集め", RegexOptions.IgnoreCase)]
    private static partial Regex CollectibleKeywordRegex();

    [GeneratedRegex(@"\b([2-9]|[1-9]\d+)\s+(diarios?|notas?|objetos?|piezas?|reliquias?|fragmentos?|llaves?|cofres?|cartas?|trinadores?|trofeos?|poderes?|journals?|notes?|items?|pieces?|relics?|shards?|keys?|chests?|letters?|collectibles?|logs?|chirpers?|trophies?|powers?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CollectibleCountRegex();

    /// <summary>
    /// Merges a newly generated/imported checklist with an existing one, preserving every item's Done flag
    /// and appending any new items/reference links without duplicates.
    /// </summary>
    public static CollectibleChecklist MergePreservingProgress(CollectibleChecklist existing, CollectibleChecklist incoming, bool appendOnly = false)
    {
        var doneByName = existing.Items
            .Where(i => i.Done)
            .Select(i => i.Name.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var doneByNumber = existing.Items
            .Where(i => i.Done)
            .Select(i => ExtractNumber(i.Name))
            .Where(n => n.HasValue)
            .Select(n => n!.Value)
            .ToHashSet();

        var mergedItems = new List<ChecklistItem>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (appendOnly)
        {
            foreach (var item in existing.Items)
            {
                if (seenKeys.Add($"{item.Area}|{item.Name}"))
                    mergedItems.Add(item);
            }
        }

        foreach (var item in incoming.Items)
        {
            var num = ExtractNumber(item.Name);
            if (!item.Done && (doneByName.Contains(item.Name.Trim()) || (num is int n && doneByNumber.Contains(n))))
                item.Done = true;

            if (seenKeys.Add($"{item.Area}|{item.Name}"))
                mergedItems.Add(item);
        }

        var mergedRefs = existing.ReferenceLinks
            .Concat(incoming.ReferenceLinks)
            .Where(r => !string.IsNullOrWhiteSpace(r.Url))
            .DistinctBy(r => r.Url, StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();

        return new CollectibleChecklist
        {
            AppId = incoming.AppId != 0 ? incoming.AppId : existing.AppId,
            AchievementApiName = !string.IsNullOrWhiteSpace(incoming.AchievementApiName) ? incoming.AchievementApiName : existing.AchievementApiName,
            Items = mergedItems,
            ReferenceLinks = mergedRefs,
            UsedAi = incoming.UsedAi,
            GeneratedAt = DateTimeOffset.UtcNow,
            SteamCounter = incoming.SteamCounter ?? existing.SteamCounter,
            SteamCounterTarget = incoming.SteamCounterTarget ?? existing.SteamCounterTarget
        };
    }

    private static int? ExtractNumber(string name)
    {
        var m = LeadingNumberRegex().Match(name ?? string.Empty);
        return m.Success && int.TryParse(m.Groups["n"].Value, out var n) ? n : null;
    }

    [GeneratedRegex(@"^(?:[•\*\-–—]\s+)(?<rest>.+)$")]
    private static partial Regex BulletItemRegex();

    [GeneratedRegex(@"^#(?<n>\d{1,3})\b")]
    private static partial Regex LeadingNumberRegex();

    [GeneratedRegex(@"(?:\b(?:todos\s+los|todas\s+las|all(?:\s+the)?|\d{2,3})\s+)(?<subject>[a-záéíóúñü]{4,24})", RegexOptions.IgnoreCase)]
    private static partial Regex SubjectAfterQuantifierRegex();

    [GeneratedRegex(@"\b(?:total\s+de|all|los|las|find|collect|locate|encuentra|localizar|recolecta)\s+(?:all\s+)?(?<n>\d{1,3})\b|\b(?<n>\d{2,3})\s+(?:chirpers?|trinadores?|diarios?|journals?|trophies?|trofeos?|collectibles?|coleccionables?|logs?|notes?|relics?|coins?|monedas?|flowers?|vessels?|vantages?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ExpectedCountRegex();
}
