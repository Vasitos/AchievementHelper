using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AchievementHelper.Localization;
using AchievementHelper.Models;

namespace AchievementHelper.Services;

/// <summary>
/// Full, untruncated section of a Steam Community Guide or web page harvested for checklist extraction.
/// </summary>
public sealed record ChecklistSourceSection(string GuideTitle, string SectionTitle, string SectionUrl, string FullText);

/// <summary>
/// Deeply harvested guide sections and reference links (full guides, wikis, interactive maps, videos) for an achievement.
/// </summary>
public sealed record ChecklistSourceBundle(List<ChecklistSourceSection> Sections, List<GuideSourceLink> ReferenceLinks);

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
/// Extracts every numbered/bulleted item or per-item section directly without LLM token limits.
/// </summary>
public static partial class StructuredChecklistExtractor
{
    private const int MaxExtractedItems = 500;

    public static List<ChecklistItem> Extract(IReadOnlyList<ChecklistSourceSection> sections)
    {
        var items = new List<ChecklistItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Pattern 1: numbered or bulleted items inside sections (e.g. "#1 - Name: Location", "12. Name - Location").
        foreach (var section in sections)
        {
            if (string.IsNullOrWhiteSpace(section.FullText) || string.IsNullOrWhiteSpace(section.SectionUrl))
                continue;

            var area = CleanAreaTitle(section.SectionTitle);
            var lines = section.FullText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            for (int i = 0; i < lines.Length && items.Count < MaxExtractedItems; i++)
            {
                var line = lines[i];
                var match = NumberedItemRegex().Match(line);
                if (!match.Success)
                    continue;

                var number = match.Groups["num"].Value;
                var rest = match.Groups["rest"].Value.Trim();
                if (rest.Length < 2)
                    continue;

                var (name, hint) = SplitNameAndHint(rest);
                // If the next line is a short location continuation (not another numbered item), attach it as hint.
                if (string.IsNullOrEmpty(hint) && i + 1 < lines.Length && !NumberedItemRegex().IsMatch(lines[i + 1]) && lines[i + 1].Length is >= 8 and <= 220)
                {
                    hint = lines[i + 1];
                    i++;
                }

                var displayName = $"#{number} {name}";
                var dedupeKey = $"{area}|{displayName}";
                if (seen.Add(dedupeKey))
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

        // Pattern 2: one-section-per-item guides (e.g. a Steam guide with 20+ sections titled "#1 ...", "Chirper 1: ...").
        if (items.Count < 3)
        {
            var numberedSections = sections
                .Where(s => !string.IsNullOrWhiteSpace(s.SectionTitle)
                            && !string.IsNullOrWhiteSpace(s.SectionUrl)
                            && NumberedSectionTitleRegex().IsMatch(s.SectionTitle))
                .ToList();

            if (numberedSections.Count >= 3)
            {
                items.Clear();
                seen.Clear();
                foreach (var section in numberedSections.Take(MaxExtractedItems))
                {
                    var name = section.SectionTitle.Trim();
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

        return items;
    }

    private static (string Name, string Hint) SplitNameAndHint(string text)
    {
        foreach (var sep in new[] { " — ", " – ", " - ", ": " })
        {
            var idx = text.IndexOf(sep, StringComparison.Ordinal);
            if (idx >= 2 && idx <= 90)
                return (text[..idx].Trim(), text[(idx + sep.Length)..].Trim());
        }

        return (Truncate(text, 90), text.Length > 90 ? text : string.Empty);
    }

    private static string CleanAreaTitle(string title)
    {
        var trimmed = title?.Trim() ?? string.Empty;
        if (trimmed.Equals("Introducción", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Introduction", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Overview", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        return trimmed;
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";

    [GeneratedRegex(@"^(?:#|No\.?\s*|N°\s*)?(?<num>\d{1,3})(?:\s*[\.\)\-:\]]\s+|\s+-\s+)(?<rest>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex NumberedItemRegex();

    [GeneratedRegex(@"^(?:#?\d{1,3}[\.\)\-:\s]|.*\b(?:#|no\.?\s*)\d{1,3}\b)", RegexOptions.IgnoreCase)]
    private static partial Regex NumberedSectionTitleRegex();
}

/// <summary>
/// Builds a checklist for collectibles, powers, or multi-step story/decision achievements from deep guide sources.
/// Uses deterministic extraction first (no token limit for 72–300+ collectibles) and chunked AI extraction for prose/steps.
/// </summary>
public sealed partial class ChecklistGenerator
{
    private const int MaxBatchChars = 4500;
    private const int MaxAiBatches = 6;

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
            : new List<ChecklistSourceSection> { new(achievement.DisplayName, string.Empty, primaryUrl, rawText) };

        var refs = guide.Sources
            .Concat(guide.FallbackSearchLinks)
            .Where(s => !string.IsNullOrWhiteSpace(s.Url))
            .DistinctBy(s => s.Url, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return GenerateFromBundleAsync(appId, achievement, new ChecklistSourceBundle(sections, refs), ai, ct);
    }

    /// <summary>
    /// Generates a full checklist from deeply harvested guide sections and reference links.
    /// Uses deterministic structured extraction for large numbered guides (e.g. 72 Chirpers) and chunked AI for prose/steps.
    /// </summary>
    public async Task<CollectibleChecklist?> GenerateFromBundleAsync(
        int appId,
        AchievementItem achievement,
        ChecklistSourceBundle bundle,
        AppSettings ai,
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

        // 1. Deterministic extraction first: handles 72, 122, 243+ collectibles with zero token limits and even without AI.
        var structuredItems = StructuredChecklistExtractor.Extract(validSections);
        var targetCount = achievement.ProgressMax is >= 2 ? (int)Math.Round(achievement.ProgressMax.Value) : (int?)null;
        var aiEnabled = !string.Equals(ai.AiProvider, AiGuideSummarizer.ProviderNone, StringComparison.OrdinalIgnoreCase);

        // If structured extraction found a substantial list (or AI is disabled), use it directly!
        if (structuredItems.Count >= 5 || (structuredItems.Count > 0 && !aiEnabled) || (targetCount is int t && structuredItems.Count >= t))
        {
            return BuildChecklist(appId, achievement, structuredItems, bundle.ReferenceLinks, usedAi: false);
        }

        // 2. Chunked AI extraction for prose guides, multi-step story/decision achievements, powers, or unstructured lists.
        if (!aiEnabled)
            return null;

        var aiItems = new List<ChecklistItem>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var batches = BuildBatches(validSections);

        foreach (var batch in batches.Take(MaxAiBatches))
        {
            ct.ThrowIfCancellationRequested();
            var batchUrls = batch
                .Select(s => s.SectionUrl.Trim())
                .Concat(allowedUrls.Take(5))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var prompt = BuildPrompt(achievement, batch, batchUrls, isRetry: false);
            var response = await _askAi(ai, prompt, ct).ConfigureAwait(false);
            var parsed = ChecklistParser.Parse(response, batchUrls);

            if (parsed is null)
            {
                var retryPrompt = BuildPrompt(achievement, batch, batchUrls, isRetry: true);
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

        // If AI failed but deterministic extraction found at least 1–4 items, return those instead of failing completely.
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
        IReadOnlyList<ChecklistSourceSection> batch,
        IReadOnlyList<string> allowedUrls,
        bool isRetry)
    {
        var lang = L.Language switch { L.English => "English", L.Japanese => "Japanese", _ => "Spanish" };
        var sb = new StringBuilder();
        sb.AppendLine($"Extract a complete checklist for this Steam achievement in {lang} using ONLY the guide text provided below.");
        sb.AppendLine("It can be collectibles (audio logs, chirpers, trophies, relics), powers/weapons, or sequential story/decision steps needed to unlock the achievement.");
        sb.AppendLine("Do NOT invent any item, location, or step that is not in the text.");
        sb.AppendLine("Reply ONLY with a valid JSON object using this exact schema:");
        sb.AppendLine("""{"items":[{"name":"Item or step name","area":"Zone or chapter (optional)","hint":"Brief location or requirement","sourceUrl":"Exact URL from the list"}]}""");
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

    [GeneratedRegex(@"(?:\b(?:todos\s+los|todas\s+las|all(?:\s+the)?|\d{2,3})\s+)(?<subject>[a-záéíóúñü]{4,24})", RegexOptions.IgnoreCase)]
    private static partial Regex SubjectAfterQuantifierRegex();
}
