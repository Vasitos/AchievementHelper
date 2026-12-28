using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AchievementHelper.Localization;
using AchievementHelper.Models;

namespace AchievementHelper.Services;

public sealed record ChecklistSourceSection(string GuideTitle, string SectionTitle, string SectionUrl, string FullText, bool IsDedicatedGuide = false);
public sealed record ChecklistSourceBundle(List<ChecklistSourceSection> Sections, List<GuideSourceLink> ReferenceLinks);
public sealed record ChecklistExtractionContext(IReadOnlyList<string> TargetTerms, IReadOnlyList<string> ExcludedTerms, string PrimarySubject, int? ExpectedCount = null);

/// <summary>
/// Parses AI checklist JSON, discards items citing URLs outside the guide's sources, and recovers complete items from truncated JSON.
/// </summary>
public static partial class ChecklistParser
{
    public static List<ChecklistItem>? Parse(string? aiResponse, IReadOnlyCollection<string> allowedSourceUrls)
    {
        if (string.IsNullOrWhiteSpace(aiResponse) || allowedSourceUrls.Count == 0)
            return null;

        var allowed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var u in allowedSourceUrls)
            if (u?.Trim() is { Length: > 0 } t) allowed.TryAdd(t, t);
        if (allowed.Count == 0)
            return null;

        var fenced = CodeFenceRegex().Match(aiResponse);
        var candidate = fenced.Success ? fenced.Groups["body"].Value.Trim() : aiResponse.Trim();
        var (first, last) = (candidate.IndexOf('{'), candidate.LastIndexOf('}'));
        if (first >= 0 && last > first && TryParseDocument(candidate[first..(last + 1)], allowed) is { Count: > 0 } parsed)
            return parsed;

        var recovered = new List<ChecklistItem>();
        foreach (Match m in ObjectRegex().Matches(aiResponse))
        {
            try { using var doc = JsonDocument.Parse(m.Value); if (TryBuildItem(doc.RootElement, allowed) is { } item) recovered.Add(item); }
            catch (JsonException) { }
        }
        return recovered.Count > 0 ? recovered : null;
    }

    private static List<ChecklistItem>? TryParseDocument(string json, Dictionary<string, string> allowed)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("items", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return null;
            var items = arr.EnumerateArray().Select(e => TryBuildItem(e, allowed)).Where(i => i is not null).Cast<ChecklistItem>().ToList();
            return items.Count > 0 ? items : null;
        }
        catch (JsonException) { return null; }
    }

    private static ChecklistItem? TryBuildItem(JsonElement e, Dictionary<string, string> allowed)
    {
        if (e.ValueKind != JsonValueKind.Object)
            return null;
        var (name, area, hint, url) = (ReadString(e, "name"), ReadString(e, "area"), ReadString(e, "hint"), ReadString(e, "sourceUrl"));
        return string.IsNullOrWhiteSpace(name) || !allowed.TryGetValue(url.Trim(), out var canonical)
            ? null
            : new ChecklistItem { Name = name.Trim(), Area = area.Trim(), Hint = hint.Trim(), SourceUrl = canonical };
    }

    private static string ReadString(JsonElement obj, string name)
    {
        foreach (var p in obj.EnumerateObject())
            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                return p.Value.GetString() ?? string.Empty;
        return string.Empty;
    }

    [GeneratedRegex(@"```(?:json)?\s*(?<body>[\s\S]*?)\s*```", RegexOptions.IgnoreCase)] private static partial Regex CodeFenceRegex();
    [GeneratedRegex(@"\{[^{}]*""name""[^{}]*""sourceUrl""[^{}]*\}", RegexOptions.IgnoreCase)] private static partial Regex ObjectRegex();
}

/// <summary>
/// Deterministic extractor for large structured collectible guides (72–500 items), with target filtering, multi-guide fusion, and zone-enriched naming.
/// </summary>
public static partial class StructuredChecklistExtractor
{
    private const int MaxExtractedItems = 500;
    private static readonly HashSet<string> BoilerplateTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "introduction", "introducción", "intro", "overview", "roadmap", "road map", "table of contents", "contents",
        "index", "índice", "summary", "resumen", "credits", "créditos", "changelog", "updates", "thanks", "gracias",
        "before you start", "antes de empezar", "about", "acerca de", "general info", "notes"
    };

    public static bool IsBoilerplateSectionTitle(string? title) => CleanAreaTitle(title) is var c && (c.Length == 0 || BoilerplateTitles.Contains(c));

    public static List<ChecklistItem> Extract(IReadOnlyList<ChecklistSourceSection> sections, ChecklistExtractionContext? context = null)
    {
        var groups = sections
            .Where(s => !string.IsNullOrWhiteSpace(s.SectionUrl) && !string.IsNullOrWhiteSpace(s.FullText))
            .GroupBy(s => s.SectionUrl.Split('#')[0], StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (groups.Count > 1)
        {
            var candidates = groups
                .Select(g => (Items: ExtractFromSections(g.ToList(), context), IsDedicated: g.Any(s => s.IsDedicatedGuide)))
                .Where(c => c.Items.Count > 0)
                .Select(c => (c.Items, c.IsDedicated, Score: ScoreCandidateList(c.Items, c.IsDedicated, context?.ExpectedCount)))
                .OrderByDescending(c => c.Score)
                .ToList();

            if (candidates.Count > 0)
            {
                var fused = FuseComplementaryGuides(candidates, context?.ExpectedCount);
                return SortNumericallyIfSequential(fused.Count > candidates[0].Items.Count ? fused : candidates[0].Items);
            }
        }

        return SortNumericallyIfSequential(ExtractFromSections(sections, context));
    }

    public static List<ChecklistItem> FuseComplementaryGuides(
        IReadOnlyList<(List<ChecklistItem> Items, bool IsDedicated, int Score)> candidates, int? expectedCount)
    {
        if (candidates.Count == 0) return [];
        var best = candidates[0].Items;
        if (expectedCount is int exp && best.Count >= exp) return best;

        var byNumber = new Dictionary<int, (ChecklistItem Item, int Quality)>();
        foreach (var (list, isDedicated, _) in candidates)
        {
            foreach (var item in list)
            {
                if (ExtractLeadingNumber(item.Name) is int n && (expectedCount is null || (n >= 1 && n <= expectedCount.Value)))
                {
                    var quality = (isDedicated ? 200 : 0) + item.Name.Length + item.Hint.Length + (item.HasArea ? 40 : 0);
                    if (!byNumber.TryGetValue(n, out var cur) || quality > cur.Quality)
                        byNumber[n] = (item, quality);
                }
            }
        }
        if (byNumber.Count > best.Count)
            return byNumber.OrderBy(kv => kv.Key).Select(kv => kv.Value.Item).ToList();

        var dedicated = candidates.Where(c => c.IsDedicated).Select(c => c.Items).ToList();
        if (dedicated.Count > 1)
        {
            var merged = dedicated.SelectMany(l => l).DistinctBy(i => $"{i.Area}|{i.Name}", StringComparer.OrdinalIgnoreCase).ToList();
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
            score += Math.Max(0, 500 - Math.Abs(candidate.Count - exp) * 8);
            if (candidate.Count >= (int)(exp * 0.85) && candidate.Count <= (int)(exp * 1.15)) score += 300;
        }
        else score += Math.Min(candidate.Count, 200) * 5;

        return score + candidate.Select(i => ExtractLeadingNumber(i.Name)).Where(n => n.HasValue).Distinct().Count() * 3;
    }

    private static List<ChecklistItem> SortNumericallyIfSequential(List<ChecklistItem> items)
    {
        if (items.Count < 3) return items;
        var numbered = items.Select((item, idx) => (Item: item, Num: ExtractLeadingNumber(item.Name), Idx: idx)).ToList();
        var valid = numbered.Where(x => x.Num.HasValue).Select(x => x.Num!.Value).ToList();
        return valid.Count >= items.Count * 0.8 && valid.Distinct().Count() >= valid.Count * 0.85
            ? numbered.OrderBy(x => x.Num ?? int.MaxValue).ThenBy(x => x.Idx).Select(x => x.Item).ToList()
            : items;
    }

    public static int? ExtractLeadingNumber(string name) =>
        LeadingHashNumberRegex().Match(name ?? string.Empty) is { Success: true } m && int.TryParse(m.Groups["n"].Value, out var n) ? n : null;

    private static List<ChecklistItem> ExtractFromSections(IReadOnlyList<ChecklistSourceSection> sections, ChecklistExtractionContext? context)
    {
        var items = new List<ChecklistItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var effective = sections.Any(s => s.IsDedicatedGuide) ? sections.Where(s => s.IsDedicatedGuide).ToList() : sections.ToList();

        // Pattern 1: numbered or subject-prefixed items inside sections.
        foreach (var sec in effective)
        {
            if (string.IsNullOrWhiteSpace(sec.FullText) || string.IsNullOrWhiteSpace(sec.SectionUrl)) continue;
            if (!string.IsNullOrWhiteSpace(sec.SectionTitle) && IsBoilerplateSectionTitle(sec.SectionTitle)) continue;

            var area = CleanAreaTitle(sec.SectionTitle);
            bool inTarget = sec.IsDedicatedGuide || context is null || MatchesAny(sec.SectionTitle, context.TargetTerms), inExcluded = false;
            var lines = sec.FullText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            for (int i = 0; i < lines.Length && items.Count < MaxExtractedItems; i++)
            {
                var matched = MatchItemLine(lines[i]);
                if (matched is null)
                {
                    if (!sec.IsDedicatedGuide && context is not null && lines[i].Length <= 80)
                    {
                        if (MatchesAny(lines[i], context.TargetTerms)) { inTarget = true; inExcluded = false; }
                        else if (MatchesAny(lines[i], context.ExcludedTerms)) { inTarget = false; inExcluded = true; }
                    }
                    continue;
                }

                var (num, rest) = matched.Value;
                if (rest.Length < 2) continue;
                var next = i + 1 < lines.Length && MatchItemLine(lines[i + 1]) is null ? lines[i + 1] : string.Empty;
                if (IsCategorySummaryLine(rest, next)) { if (CountOnlyLineRegex().IsMatch(next)) i++; continue; }

                var (rawName, hint) = SplitNameAndHint(rest);
                if (string.IsNullOrEmpty(hint) && next.Length is >= 8 and <= 240 && !LooksLikeSubHeading(next, context)) { hint = next; i++; }

                if (!sec.IsDedicatedGuide && context is not null)
                {
                    var hitsTarget = MatchesAny($"{rawName} {hint}", context.TargetTerms);
                    if ((inExcluded && !hitsTarget) || (MatchesAny(rawName, context.ExcludedTerms) && !hitsTarget) || (!inTarget && !hitsTarget))
                        continue;
                }

                var itemArea = MatchItemLine(area) is not null ? string.Empty : area;
                var displayName = BuildDescriptiveName(num, rawName, itemArea, hint, context);
                if (seen.Add($"{itemArea}|{displayName}"))
                    items.Add(new ChecklistItem { Name = displayName, Area = itemArea, Hint = Truncate(hint, 220), SourceUrl = sec.SectionUrl });
            }
        }

        // Pattern 2: one-section-per-item guides.
        if (items.Count < 3)
        {
            var numberedSecs = effective.Where(s => !string.IsNullOrWhiteSpace(s.SectionTitle) && !string.IsNullOrWhiteSpace(s.SectionUrl)
                && !IsBoilerplateSectionTitle(s.SectionTitle) && NumberedSectionTitleRegex().IsMatch(s.SectionTitle)
                && (s.IsDedicatedGuide || context is null || MatchesAny(s.SectionTitle, context.TargetTerms) || !MatchesAny(s.SectionTitle, context.ExcludedTerms))).ToList();
            if (numberedSecs.Count >= 3)
            {
                items.Clear(); seen.Clear();
                foreach (var sec in numberedSecs.Take(MaxExtractedItems))
                {
                    var name = CleanAreaTitle(sec.SectionTitle);
                    if (!seen.Add(name)) continue;
                    var first = sec.FullText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
                    items.Add(new ChecklistItem { Name = name, Hint = Truncate(first, 220), SourceUrl = sec.SectionUrl });
                }
            }
        }

        // Pattern 3: bulleted lists in dedicated guides.
        if (items.Count < 3)
        {
            int idx = 0;
            foreach (var sec in effective.Where(s => s.IsDedicatedGuide && !string.IsNullOrWhiteSpace(s.FullText) && !string.IsNullOrWhiteSpace(s.SectionUrl)))
            {
                if (!string.IsNullOrWhiteSpace(sec.SectionTitle) && IsBoilerplateSectionTitle(sec.SectionTitle)) continue;
                var area = CleanAreaTitle(sec.SectionTitle);
                foreach (var line in sec.FullText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (items.Count >= MaxExtractedItems) break;
                    var bm = BulletItemRegex().Match(line);
                    if (!bm.Success) continue;
                    var rest = bm.Groups["rest"].Value.Trim();
                    if (rest.Length < 4 || IsCategorySummaryLine(rest, string.Empty)) continue;
                    var (rawName, hint) = SplitNameAndHint(rest);
                    var displayName = BuildDescriptiveName((++idx).ToString(), rawName, area, hint, context);
                    if (seen.Add($"{area}|{displayName}"))
                        items.Add(new ChecklistItem { Name = displayName, Area = area, Hint = Truncate(hint, 220), SourceUrl = sec.SectionUrl });
                }
            }
        }

        return items;
    }

    private static bool IsCategorySummaryLine(string rest, string next) =>
        TrailingCountSummaryRegex().IsMatch(rest) || (rest.Length <= 45 && CountOnlyLineRegex().IsMatch(next));

    private static bool LooksLikeSubHeading(string line, ChecklistExtractionContext? ctx) =>
        line.Length <= 60 && (line.EndsWith(':') || (ctx is not null && (MatchesAny(line, ctx.TargetTerms) || MatchesAny(line, ctx.ExcludedTerms))));

    private static string BuildDescriptiveName(string num, string rawName, string area, string hint, ChecklistExtractionContext? ctx)
    {
        var name = rawName.Trim().TrimEnd(':', '-', '—', '–');
        if (!string.IsNullOrWhiteSpace(name) && (ctx is null || !ctx.TargetTerms.Any(t => t.Equals(name, StringComparison.OrdinalIgnoreCase))))
            return $"#{num} — {name}";
        var subject = !string.IsNullOrWhiteSpace(ctx?.PrimarySubject) ? ctx.PrimarySubject : name;
        if (!string.IsNullOrWhiteSpace(area)) return string.IsNullOrWhiteSpace(subject) ? $"#{num} — {area}" : $"#{num} — {subject} ({area})";
        if (!string.IsNullOrWhiteSpace(hint)) return string.IsNullOrWhiteSpace(subject) ? $"#{num} — {Truncate(hint, 48)}" : $"#{num} — {subject}: {Truncate(hint, 48)}";
        return string.IsNullOrWhiteSpace(subject) ? $"#{num}" : $"#{num} — {subject}";
    }

    private static bool MatchesAny(string text, IReadOnlyList<string> terms) =>
        !string.IsNullOrWhiteSpace(text) && terms.Any(t => t.Length >= 4 && text.Contains(t, StringComparison.OrdinalIgnoreCase));

    private static (string Name, string Hint) SplitNameAndHint(string text)
    {
        foreach (var sep in new[] { " — ", " – ", " - ", ": " })
        {
            var idx = text.IndexOf(sep, StringComparison.Ordinal);
            if (idx is >= 2 and <= 90) return (text[..idx].Trim(), text[(idx + sep.Length)..].Trim());
        }
        if (text.Length <= 85) return (text, string.Empty);
        var brk = text.IndexOfAny(['.', ';'], 18, Math.Min(65, text.Length - 18));
        if (brk > 0 && brk + 2 < text.Length) return (text[..brk].Trim(), text[(brk + 1)..].Trim());
        var sp = text.LastIndexOf(' ', Math.Min(75, text.Length - 1));
        return sp >= 25 && sp + 2 < text.Length ? (text[..sp].Trim() + "…", "…" + text[(sp + 1)..].Trim()) : (Truncate(text, 85), string.Empty);
    }

    private static (string Number, string Body)? MatchItemLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        if (NumberedItemRegex().Match(line) is { Success: true } m1) return (m1.Groups["num"].Value, m1.Groups["rest"].Value.Trim());
        if (PrefixedCollectibleRegex().Match(line) is { Success: true } m2) return (m2.Groups["num"].Value, m2.Groups["rest"].Value.Trim());
        return null;
    }

    private static string CleanAreaTitle(string? title) => (title ?? string.Empty).Trim().TrimEnd(':', '-', '—', '–').Trim();
    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";

    [GeneratedRegex(@"^(?:[•\*\-–—]\s+)(?<rest>.+)$")] private static partial Regex BulletItemRegex();
    [GeneratedRegex(@"^#(?<n>\d{1,3})\b")] private static partial Regex LeadingHashNumberRegex();
    [GeneratedRegex(@"^(?:#|No\.?\s*|N°\s*)?(?<num>\d{1,3})(?:/\d{1,3})?(?:\s*[\.\)\-–—:\]]\s+|\s+[-–—]\s+)(?<rest>.+)$", RegexOptions.IgnoreCase)] private static partial Regex NumberedItemRegex();
    [GeneratedRegex(@"^(?:[A-Za-zÁÉÍÓÚÑáéíóúñ]+(?:\s+[A-Za-zÁÉÍÓÚÑáéíóúñ]+){0,2})\s*(?:#|No\.?\s*|N°\s*)?(?<num>\d{1,3})(?:/\d{1,3})?\s*[:\-–—\.]\s*(?<rest>.+)$", RegexOptions.IgnoreCase)] private static partial Regex PrefixedCollectibleRegex();
    [GeneratedRegex(@"^(?:#?\d{1,3}[\.\)\-:\s]|.*\b(?:#|no\.?\s*)\d{1,3}\b)", RegexOptions.IgnoreCase)] private static partial Regex NumberedSectionTitleRegex();
    [GeneratedRegex(@"^\s*(?:\(\d{1,3}\)|\d{1,3}\s*/\s*\d{1,3})\s*$")] private static partial Regex CountOnlyLineRegex();
    [GeneratedRegex(@"(?:\(\d{1,3}\)|\b\d{1,3}\s*/\s*\d{1,3})\s*$")] private static partial Regex TrailingCountSummaryRegex();
}

/// <summary>
/// Builds checklists for collectibles, powers, or multi-step story achievements using structured extraction first and chunked AI for prose/steps.
/// </summary>
public sealed partial class ChecklistGenerator(Func<AppSettings, string, CancellationToken, Task<string?>> askAi)
{
    private const int MaxBatchChars = 4500, MaxAiBatches = 6;
    private static readonly string[] GenericOtherCategories =
    [
        "Story Related", "Collectable", "Collectibles", "Miscellaneous", "Achievements", "Weapons", "Blueprints", "Scanners",
        "Upgrades", "Polygons", "Testing Grounds", "Armas", "Planos", "Escáneres", "Mejoras", "Logros", "Historia", "Varios", "Combate"
    ];
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "todos", "todas", "los", "las", "del", "con", "para", "juego", "logro", "modo", "historia", "veces",
        "find", "collect", "obtain", "unlock", "complete", "every", "single", "game", "story", "mode", "times", "with", "from", "into", "your", "that", "this"
    };

    public ChecklistGenerator(AiGuideSummarizer summarizer) : this(summarizer.AskAsync) { }

    public static bool LooksCollectible(AchievementItem a) =>
        a.ProgressMax is >= 2 || ($"{a.DisplayName} {a.DisplayNameEnglish} {a.Description}" is var t && !string.IsNullOrWhiteSpace(t) && (CollectibleKeywordRegex().IsMatch(t) || CollectibleCountRegex().IsMatch(t)));

    public static int? DetectExpectedCount(AchievementItem a, AchievementGuide? guide = null)
    {
        if (a.ProgressMax is >= 2 and <= 500) return (int)Math.Round(a.ProgressMax.Value);
        foreach (Match m in ExpectedCountRegex().Matches($"{a.Description}\n{guide?.SummaryText}"))
            if (int.TryParse(m.Groups["n"].Value, out var n) && n is >= 2 and <= 500) return n;
        return null;
    }

    public static List<string> ExtractSubjectKeywords(AchievementItem a) =>
        SubjectAfterQuantifierRegex().Matches($"{a.Description} {a.DisplayName} {a.DisplayNameEnglish}")
            .Select(m => m.Groups["subject"].Value.Trim())
            .Where(w => w.Length >= 4 && !StopWords.Contains(w))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();

    public static ChecklistExtractionContext BuildExtractionContext(AchievementItem a, IEnumerable<string>? siblingNames = null, AchievementGuide? guide = null)
    {
        var subjects = ExtractSubjectKeywords(a);
        var targets = new[] { a.DisplayName, a.DisplayNameEnglish }
            .Concat(subjects)
            .Concat(subjects.Select(ToSingular))
            .Where(t => !string.IsNullOrWhiteSpace(t) && t.Trim().Length >= 4)
            .Select(t => t!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var excluded = GenericOtherCategories.Concat((siblingNames ?? []).SelectMany(s =>
        {
            var t = s?.Trim() ?? string.Empty;
            return t.StartsWith("The ", StringComparison.OrdinalIgnoreCase) && t.Length >= 8 ? new[] { t, t[4..].Trim() } : [t];
        }))
        .Where(e => e.Length >= 4 && !targets.Any(t => t.Contains(e, StringComparison.OrdinalIgnoreCase) || e.Contains(t, StringComparison.OrdinalIgnoreCase)))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

        var primary = subjects.FirstOrDefault() is { } s ? (ToSingular(s) ?? s) : a.DisplayName.Trim();
        return new ChecklistExtractionContext(targets, excluded, primary, DetectExpectedCount(a, guide));
    }

    public Task<CollectibleChecklist?> GenerateAsync(int appId, AchievementItem a, AchievementGuide guide, AppSettings ai, CancellationToken ct = default)
    {
        var raw = string.IsNullOrWhiteSpace(guide.RawSourceText) ? guide.SummaryText : guide.RawSourceText;
        var primaryUrl = guide.Sources.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Url))?.Url?.Trim() ?? string.Empty;
        var sections = string.IsNullOrWhiteSpace(primaryUrl) ? [] : new List<ChecklistSourceSection> { new(a.DisplayName, string.Empty, primaryUrl, raw, IsDedicatedGuide: true) };
        var refs = guide.Sources.Concat(guide.FallbackSearchLinks).Where(s => !string.IsNullOrWhiteSpace(s.Url)).DistinctBy(s => s.Url, StringComparer.OrdinalIgnoreCase).ToList();
        return GenerateFromBundleAsync(appId, a, new ChecklistSourceBundle(sections, refs), ai, ct: ct);
    }

    public async Task<CollectibleChecklist?> GenerateFromBundleAsync(
        int appId, AchievementItem a, ChecklistSourceBundle bundle, AppSettings ai, IEnumerable<string>? siblingNames = null, CancellationToken ct = default)
    {
        var valid = bundle.Sections.Where(s => !string.IsNullOrWhiteSpace(s.SectionUrl) && !string.IsNullOrWhiteSpace(s.FullText)).ToList();
        var allowedUrls = valid.Select(s => s.SectionUrl.Trim()).Concat(bundle.ReferenceLinks.Select(r => r.Url?.Trim() ?? string.Empty))
            .Where(u => !string.IsNullOrWhiteSpace(u)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (allowedUrls.Count == 0) return null;

        var ctx = BuildExtractionContext(a, siblingNames);
        var structured = StructuredChecklistExtractor.Extract(valid, ctx);
        var aiEnabled = !string.Equals(ai.AiProvider, AiGuideSummarizer.ProviderNone, StringComparison.OrdinalIgnoreCase);

        if (structured.Count >= 5 || (structured.Count > 0 && !aiEnabled) || (ctx.ExpectedCount is int t && structured.Count >= t))
            return BuildChecklist(appId, a, structured, bundle.ReferenceLinks, usedAi: false);
        if (!aiEnabled) return null;

        var aiSections = valid.Any(s => s.IsDedicatedGuide)
            ? valid.Where(s => s.IsDedicatedGuide).ToList()
            : valid.Where(s => string.IsNullOrWhiteSpace(s.SectionTitle) || !StructuredChecklistExtractor.IsBoilerplateSectionTitle(s.SectionTitle)).ToList();

        var aiItems = new List<ChecklistItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var batch in BuildBatches(aiSections).Take(MaxAiBatches))
        {
            ct.ThrowIfCancellationRequested();
            var batchUrls = batch.Select(s => s.SectionUrl.Trim()).Concat(allowedUrls.Take(5)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var parsed = ChecklistParser.Parse(await askAi(ai, BuildPrompt(a, ctx, batch, batchUrls, false), ct).ConfigureAwait(false), batchUrls)
                ?? ChecklistParser.Parse(await askAi(ai, BuildPrompt(a, ctx, batch, batchUrls, true), ct).ConfigureAwait(false), batchUrls);
            if (parsed is null) continue;
            foreach (var item in parsed)
                if (seen.Add($"{item.Area}|{item.Name}")) aiItems.Add(item);
        }

        return aiItems.Count > 0 ? BuildChecklist(appId, a, aiItems, bundle.ReferenceLinks, usedAi: true)
            : structured.Count > 0 ? BuildChecklist(appId, a, structured, bundle.ReferenceLinks, usedAi: false) : null;
    }

    public static CollectibleChecklist MergePreservingProgress(CollectibleChecklist existing, CollectibleChecklist incoming, bool appendOnly = false)
    {
        var doneNames = existing.Items.Where(i => i.Done).Select(i => i.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var doneNums = existing.Items.Where(i => i.Done).Select(i => StructuredChecklistExtractor.ExtractLeadingNumber(i.Name)).Where(n => n.HasValue).Select(n => n!.Value).ToHashSet();

        var merged = new List<ChecklistItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (appendOnly)
            foreach (var item in existing.Items) if (seen.Add($"{item.Area}|{item.Name}")) merged.Add(item);

        foreach (var item in incoming.Items)
        {
            var num = StructuredChecklistExtractor.ExtractLeadingNumber(item.Name);
            if (!item.Done && (doneNames.Contains(item.Name.Trim()) || (num is int n && doneNums.Contains(n))))
                item.Done = true;
            if (seen.Add($"{item.Area}|{item.Name}")) merged.Add(item);
        }

        return new CollectibleChecklist
        {
            AppId = incoming.AppId != 0 ? incoming.AppId : existing.AppId,
            AchievementApiName = !string.IsNullOrWhiteSpace(incoming.AchievementApiName) ? incoming.AchievementApiName : existing.AchievementApiName,
            Items = merged,
            ReferenceLinks = existing.ReferenceLinks.Concat(incoming.ReferenceLinks).Where(r => !string.IsNullOrWhiteSpace(r.Url)).DistinctBy(r => r.Url, StringComparer.OrdinalIgnoreCase).Take(10).ToList(),
            UsedAi = incoming.UsedAi,
            GeneratedAt = DateTimeOffset.UtcNow,
            SteamCounter = incoming.SteamCounter ?? existing.SteamCounter,
            SteamCounterTarget = incoming.SteamCounterTarget ?? existing.SteamCounterTarget
        };
    }

    private static CollectibleChecklist BuildChecklist(int appId, AchievementItem a, List<ChecklistItem> items, List<GuideSourceLink> refs, bool usedAi) => new()
    {
        AppId = appId,
        AchievementApiName = a.ApiName,
        Items = items,
        ReferenceLinks = refs.Where(r => !string.IsNullOrWhiteSpace(r.Url)).DistinctBy(r => r.Url, StringComparer.OrdinalIgnoreCase).Take(8).ToList(),
        UsedAi = usedAi,
        GeneratedAt = DateTimeOffset.UtcNow,
        SteamCounter = a.ProgressCurrent.HasValue ? (int)Math.Round(a.ProgressCurrent.Value) : null,
        SteamCounterTarget = a.ProgressMax is > 0 ? (int)Math.Round(a.ProgressMax.Value) : null
    };

    private static List<List<ChecklistSourceSection>> BuildBatches(List<ChecklistSourceSection> sections)
    {
        var batches = new List<List<ChecklistSourceSection>>();
        var current = new List<ChecklistSourceSection>();
        int chars = 0;
        foreach (var s in sections)
        {
            var text = s.FullText.Length <= MaxBatchChars ? s.FullText : s.FullText[..MaxBatchChars];
            if (current.Count > 0 && chars + text.Length > MaxBatchChars) { batches.Add(current); current = []; chars = 0; }
            current.Add(s with { FullText = text });
            chars += text.Length;
        }
        if (current.Count > 0) batches.Add(current);
        return batches;
    }

    private static string BuildPrompt(AchievementItem a, ChecklistExtractionContext ctx, IReadOnlyList<ChecklistSourceSection> batch, IReadOnlyList<string> allowedUrls, bool isRetry)
    {
        var lang = L.Language switch { L.English => "English", L.Japanese => "Japanese", _ => "Spanish" };
        var sb = new StringBuilder();
        sb.AppendLine($"Extract a checklist in {lang} ONLY for \"{a.DisplayName}\" ({ctx.PrimarySubject}) using ONLY the guide text below.");
        sb.AppendLine("Include ONLY collectibles, powers, or story/decision steps for THIS achievement; ignore other achievements, categories, or count summaries like '7/72'.");
        if (ctx.ExcludedTerms.Count > 0) sb.AppendLine($"Exclude: {string.Join(", ", ctx.ExcludedTerms.Take(12))}.");
        sb.AppendLine("""Reply ONLY with valid JSON: {"items":[{"name":"Specific item or zone name","area":"Zone (optional)","hint":"Brief location/step","sourceUrl":"Exact URL from list"}]}""");
        sb.AppendLine("Allowed sourceUrls:");
        foreach (var u in allowedUrls) sb.AppendLine($"- {u}");
        if (isRetry) sb.AppendLine("IMPORTANT: Previous reply was invalid JSON or used an unlisted URL. Return ONLY valid JSON.");
        sb.AppendLine($"\nAchievement: {a.DisplayName} {(a.HasDifferentEnglishName ? $"({a.DisplayNameEnglish})" : "")}\nDescription: {a.Description}\nGuide sections:");
        foreach (var s in batch) sb.AppendLine($"--- [{s.SectionTitle}] ({s.SectionUrl}) ---\n{s.FullText}");
        return sb.ToString();
    }

    private static string? ToSingular(string w) =>
        w.EndsWith("es", StringComparison.OrdinalIgnoreCase) && w.Length >= 6 ? w[..^2]
        : w.EndsWith('s') && !w.EndsWith("ss", StringComparison.OrdinalIgnoreCase) && w.Length >= 5 ? w[..^1] : null;

    [GeneratedRegex(@"\b(todos|todas|recolecta\w*|colecciona\w*|coleccionables?|diarios?|reliquias?|fragmentos?|tesoros?|secretos?|trinadores?|trofeos?|poderes?|habilidades?|collect\w*|find all|all \d+|journals?|relics?|shards?|logs?|treasures?|secrets?|collectibles?|audio logs?|notes?|documents?|chirpers?|trophies?|powers?)\b|すべて|集め", RegexOptions.IgnoreCase)] private static partial Regex CollectibleKeywordRegex();
    [GeneratedRegex(@"\b([2-9]|[1-9]\d+)\s+(diarios?|notas?|objetos?|piezas?|reliquias?|fragmentos?|llaves?|cofres?|cartas?|trinadores?|trofeos?|poderes?|journals?|notes?|items?|pieces?|relics?|shards?|keys?|chests?|letters?|collectibles?|logs?|chirpers?|trophies?|powers?)\b", RegexOptions.IgnoreCase)] private static partial Regex CollectibleCountRegex();
    [GeneratedRegex(@"(?:\b(?:todos\s+los|todas\s+las|all(?:\s+the)?|\d{2,3})\s+)(?<subject>[a-záéíóúñü]{4,24})", RegexOptions.IgnoreCase)] private static partial Regex SubjectAfterQuantifierRegex();
    [GeneratedRegex(@"\b(?:total\s+de|all|los|las|find|collect|locate|encuentra|localizar|recolecta)\s+(?:all\s+)?(?<n>\d{1,3})\b|\b(?<n>\d{2,3})\s+(?:chirpers?|trinadores?|diarios?|journals?|trophies?|trofeos?|collectibles?|coleccionables?|logs?|notes?|relics?|coins?|monedas?|flowers?|vessels?|vantages?)\b", RegexOptions.IgnoreCase)] private static partial Regex ExpectedCountRegex();
}
