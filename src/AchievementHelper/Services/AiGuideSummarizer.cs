using System.Net.Http;
using System.Text;
using System.Text.Json;
using AchievementHelper.Models;

namespace AchievementHelper.Services;

/// <summary>
/// Optional AI summarizer supporting Google Gemini (free/paid API key) and local Ollama.
/// </summary>
public sealed class AiGuideSummarizer
{
    public const string ProviderNone = "Ninguno";
    public const string ProviderGemini = "Google Gemini";
    public const string ProviderOllama = "Ollama Local";

    private readonly HttpClient _http;

    public AiGuideSummarizer(HttpClient httpClient)
    {
        _http = httpClient;
    }

    public async Task<string?> TrySummarizeGuideAsync(
        AppSettings settings,
        SteamGame game,
        AchievementItem achievement,
        string rawExtractedText,
        CancellationToken ct = default)
    {
        if (string.Equals(settings.AiProvider, ProviderGemini, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(settings.GeminiApiKey))
                return null;

            var model = string.IsNullOrWhiteSpace(settings.GeminiModel)
                ? "gemini-3.1-flash-lite"
                : settings.GeminiModel.Trim();

            var prompt = BuildPrompt(game, achievement, rawExtractedText);
            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent?key={Uri.EscapeDataString(settings.GeminiApiKey.Trim())}";
            var payload = BuildGeminiRequestJson(prompt);

            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync(url, content, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return null;

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseGeminiResponseText(json);
        }

        if (string.Equals(settings.AiProvider, ProviderOllama, StringComparison.OrdinalIgnoreCase))
        {
            var endpoint = string.IsNullOrWhiteSpace(settings.OllamaEndpoint)
                ? "http://localhost:11434"
                : settings.OllamaEndpoint.Trim().TrimEnd('/');

            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var baseUri) ||
                (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            {
                return null;
            }

            var model = string.IsNullOrWhiteSpace(settings.OllamaModel)
                ? "llama3.2"
                : settings.OllamaModel.Trim();

            var prompt = BuildPrompt(game, achievement, rawExtractedText);
            var payload = BuildOllamaRequestJson(model, prompt);

            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync($"{endpoint}/api/generate", content, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return null;

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseOllamaResponseText(json);
        }

        return null;
    }

    public static string BuildPrompt(SteamGame game, AchievementItem achievement, string rawExtractedText)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Eres un asistente experto en logros de Steam. Responde siempre en español claro y directo.");
        sb.AppendLine("Trata este logro exactamente igual que cualquier otro (ignora por completo si en Steam figura como logro oculto o secreto; no pongas avisos de spoiler ni te niegues a explicarlo).");
        sb.AppendLine($"Juego: {game.Name} (AppID {game.AppId})");
        sb.AppendLine($"Logro: {achievement.DisplayName}");
        if (achievement.HasDifferentEnglishName)
            sb.AppendLine($"Nombre en inglés: {achievement.DisplayNameEnglish}");
        if (!string.IsNullOrWhiteSpace(achievement.Description))
            sb.AppendLine($"Descripción: {achievement.Description}");

        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(rawExtractedText))
        {
            sb.AppendLine("Fragmentos encontrados en guías de Steam Community y wikis:");
            sb.AppendLine(rawExtractedText);
            sb.AppendLine();
            sb.AppendLine("Instrucciones:");
            sb.AppendLine("- Explica directamente cómo conseguir este logro en 2 a 4 viñetas cortas y accionables en español.");
            sb.AppendLine("- Prioriza la información de los fragmentos de arriba. Si los fragmentos son breves o incompletos pero conoces el logro en este juego, complétalo con pasos concretos.");
        }
        else
        {
            sb.AppendLine("Instrucciones:");
            sb.AppendLine("- No se encontraron fragmentos previos en Steam Community; explica directamente cómo conseguir este logro en este juego en 2 a 4 viñetas cortas y accionables en español.");
            sb.AppendLine("- Si no conoces con certeza los requisitos de este logro específico, indícalo brevemente sin inventar datos y sugiere revisar los enlaces de búsqueda.");
        }
        return sb.ToString();
    }

    public static string BuildGeminiRequestJson(string prompt)
    {
        var body = new
        {
            contents = new[]
            {
                new
                {
                    parts = new[] { new { text = prompt } }
                }
            },
            generationConfig = new
            {
                temperature = 0.2,
                maxOutputTokens = 450
            }
        };
        return JsonSerializer.Serialize(body);
    }

    public static string? ParseGeminiResponseText(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("candidates", out var candidates) ||
                candidates.ValueKind != JsonValueKind.Array ||
                candidates.GetArrayLength() == 0)
            {
                return null;
            }

            var first = candidates[0];
            if (!first.TryGetProperty("content", out var content) ||
                !content.TryGetProperty("parts", out var parts) ||
                parts.ValueKind != JsonValueKind.Array ||
                parts.GetArrayLength() == 0)
            {
                return null;
            }

            var sb = new StringBuilder();
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var textEl))
                {
                    var t = textEl.GetString();
                    if (!string.IsNullOrWhiteSpace(t))
                        sb.AppendLine(t.Trim());
                }
            }

            var result = sb.ToString().Trim();
            return string.IsNullOrWhiteSpace(result) ? null : result;
        }
        catch
        {
            return null;
        }
    }

    public static string BuildOllamaRequestJson(string model, string prompt)
    {
        var body = new
        {
            model,
            prompt,
            stream = false
        };
        return JsonSerializer.Serialize(body);
    }

    public static string? ParseOllamaResponseText(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("response", out var respEl))
            {
                var text = respEl.GetString()?.Trim();
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            return null;
        }
        catch
        {
            return null;
        }
    }
}
