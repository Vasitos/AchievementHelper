namespace AchievementHelper.Models;

/// <summary>
/// Persisted user settings for Steam profile connection, last selected game, and optional AI summarizer.
/// </summary>
public sealed class AppSettings
{
    public const string DefaultOpenAiEndpoint = "https://text.pollinations.ai/v1";
    public const string DefaultOpenAiModel = "openai-fast";

    public string SteamProfileInput { get; set; } = string.Empty;
    public string SteamApiKey { get; set; } = string.Empty;
    public int? LastSelectedAppId { get; set; }
    public string? LastSelectedGameName { get; set; }

    /// <summary>"es", "en" or "ja". Empty follows the language of the system.</summary>
    public string Language { get; set; } = string.Empty;
    public bool AutoUpdate { get; set; } = true;

    // Optional AI summarizer settings. A new user starts with Pollinations, which is free and needs no key.
    public string AiProvider { get; set; } = "Compatible con OpenAI";
    public string GeminiApiKey { get; set; } = string.Empty;
    public string GeminiModel { get; set; } = "gemini-3.1-flash-lite";
    public string OpenRouterApiKey { get; set; } = string.Empty;
    public string OpenRouterModel { get; set; } = "openrouter/free";
    public string OpenAiEndpoint { get; set; } = DefaultOpenAiEndpoint;
    public string OpenAiApiKey { get; set; } = string.Empty;
    public string OpenAiModel { get; set; } = DefaultOpenAiModel;
    public string OllamaEndpoint { get; set; } = "http://localhost:11434";
    public string OllamaModel { get; set; } = "llama3.2";
}
