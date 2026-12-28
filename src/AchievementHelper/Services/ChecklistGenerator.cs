using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AchievementHelper.Models;

namespace AchievementHelper.Services;

/// <summary>
/// Parses the JSON checklist returned by the AI and discards any item that cites a URL not present in the guide's sources.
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
        if (json is null)
            return null;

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
                if (entry.ValueKind != JsonValueKind.Object)
                    continue;

                var name = ReadString(entry, "name");
                var hint = ReadString(entry, "hint");
                var sourceUrl = ReadString(entry, "sourceUrl");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(sourceUrl))
                    continue;
                if (!allowed.TryGetValue(sourceUrl.Trim(), out var canonicalUrl))
                    continue;

                items.Add(new ChecklistItem
                {
                    Name = name.Trim(),
                    Hint = hint.Trim(),
                    SourceUrl = canonicalUrl
                });
            }

            return items.Count > 0 ? items : null;
        }
        catch (JsonException)
        {
            return null;
        }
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
}

/// <summary>
/// Builds a collectible checklist strictly from an achievement's guide sources using the configured AI provider.
/// </summary>
public sealed partial class ChecklistGenerator
{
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
    /// Heuristic to decide whether an achievement looks like a collectible/multi-item achievement.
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
    /// Returns null without calling the AI when the guide has no sources or the AI is turned off.
    /// Retries once if the AI returns malformed JSON.
    /// </summary>
    public async Task<CollectibleChecklist?> GenerateAsync(
        int appId,
        AchievementItem achievement,
        AchievementGuide guide,
        AppSettings ai,
        CancellationToken ct = default)
    {
        var allowedUrls = guide.Sources
            .Select(s => s.Url?.Trim())
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Cast<string>()
            .ToList();

        if (allowedUrls.Count == 0 || string.Equals(ai.AiProvider, AiGuideSummarizer.ProviderNone, StringComparison.OrdinalIgnoreCase))
            return null;

        var prompt = BuildPrompt(achievement, guide, allowedUrls, isRetry: false);
        var response = await _askAi(ai, prompt, ct).ConfigureAwait(false);
        var items = ChecklistParser.Parse(response, allowedUrls);

        if (items is null)
        {
            var retryPrompt = BuildPrompt(achievement, guide, allowedUrls, isRetry: true);
            response = await _askAi(ai, retryPrompt, ct).ConfigureAwait(false);
            items = ChecklistParser.Parse(response, allowedUrls);
        }

        if (items is null)
            return null;

        int? steamCounter = achievement.ProgressCurrent.HasValue ? (int)Math.Round(achievement.ProgressCurrent.Value) : null;
        int? steamTarget = achievement.ProgressMax.HasValue && achievement.ProgressMax.Value > 0
            ? (int)Math.Round(achievement.ProgressMax.Value)
            : null;

        return new CollectibleChecklist
        {
            AppId = appId,
            AchievementApiName = achievement.ApiName,
            Items = items,
            GeneratedAt = DateTimeOffset.UtcNow,
            SteamCounter = steamCounter,
            SteamCounterTarget = steamTarget
        };
    }

    private static string BuildPrompt(AchievementItem achievement, AchievementGuide guide, IReadOnlyList<string> allowedUrls, bool isRetry)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Extrae una lista de coleccionables para este logro de Steam usando SOLO el texto de la guía y las fuentes dadas.");
        sb.AppendLine("No inventes ningún ítem ni ninguna ubicación que no aparezca en el texto. Si faltan datos, devuelve solo los ítems confirmados.");
        sb.AppendLine("Responde ÚNICAMENTE con un objeto JSON válido con esta forma exacta:");
        sb.AppendLine("""{"items":[{"name":"Nombre del ítem","hint":"Ubicación breve","sourceUrl":"URL exacta de la lista"}]}""");
        sb.AppendLine("Cada sourceUrl DEBE ser una de estas URLs exactas:");
        foreach (var url in allowedUrls)
            sb.AppendLine($"- {url}");

        if (isRetry)
            sb.AppendLine("IMPORTANTE: Tu respuesta anterior no era JSON válido o usó URLs fuera de la lista. Devuelve SOLO el JSON, sin texto extra.");

        sb.AppendLine();
        sb.AppendLine($"Logro: {achievement.DisplayName}");
        if (!string.IsNullOrWhiteSpace(achievement.Description))
            sb.AppendLine($"Descripción: {achievement.Description}");
        sb.AppendLine("Texto de la guía:");
        sb.AppendLine(string.IsNullOrWhiteSpace(guide.RawSourceText) ? guide.SummaryText : guide.RawSourceText);
        return sb.ToString();
    }

    [GeneratedRegex(@"\b(todos|todas|recolecta\w*|colecciona\w*|coleccionables?|diarios?|reliquias?|fragmentos?|tesoros?|secretos?|collect\w*|find all|all \d+|journals?|relics?|shards?|logs?|treasures?|secrets?|collectibles?|audio logs?|notes?|documents?)\b|すべて|集め", RegexOptions.IgnoreCase)]
    private static partial Regex CollectibleKeywordRegex();

    [GeneratedRegex(@"\b([2-9]|[1-9]\d+)\s+(diarios?|notas?|objetos?|piezas?|reliquias?|fragmentos?|llaves?|cofres?|cartas?|journals?|notes?|items?|pieces?|relics?|shards?|keys?|chests?|letters?|collectibles?|logs?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CollectibleCountRegex();
}
