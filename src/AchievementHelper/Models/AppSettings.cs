namespace AchievementHelper.Models;

/// <summary>
/// Persisted user settings for Steam profile connection, last selected game, and optional AI summarizer.
/// </summary>
public sealed class AppSettings
{
    public string SteamProfileInput { get; set; } = string.Empty;
    public string SteamApiKey { get; set; } = string.Empty;
    public int? LastSelectedAppId { get; set; }
    public string? LastSelectedGameName { get; set; }

    // Optional AI summarizer settings
    public string AiProvider { get; set; } = "Ninguno";
    public string GeminiApiKey { get; set; } = string.Empty;
    public string GeminiModel { get; set; } = "gemini-3.1-flash-lite";
    public string OllamaEndpoint { get; set; } = "http://localhost:11434";
    public string OllamaModel { get; set; } = "llama3.2";
}
