namespace AchievementHelper.Models;

/// <summary>
/// Persisted user settings for Steam profile connection, last selected game, and optional AI summarizer.
/// </summary>
public sealed class AppSettings
{
    public const string DefaultOpenAiEndpoint = "https://text.pollinations.ai/v1";
    public const string DefaultOpenAiModel = "openai-fast";
    public const double DefaultOverlayOpacity = 0.85;

    public string SteamProfileInput { get; set; } = string.Empty;
    public string SteamApiKey { get; set; } = string.Empty;
    public int? LastSelectedAppId { get; set; }
    public string? LastSelectedGameName { get; set; }

    /// <summary>"es", "en" or "ja". Empty follows the language of the system.</summary>
    public string Language { get; set; } = string.Empty;
    public bool AutoUpdate { get; set; } = true;

    // Overlay over the game. Modes are stored in Spanish: "Anclado", "Pendientes" or "Guía".
    public int? OverlayX { get; set; }
    public int? OverlayY { get; set; }
    public int OverlayWidth { get; set; } = 340;
    public int OverlayHeight { get; set; } = 420;
    public double OverlayOpacity { get; set; } = DefaultOverlayOpacity;
    public string OverlayMode { get; set; } = "Guía";
    public bool OverlayClickThrough { get; set; }
    public bool OverlayLocked { get; set; }
    public bool OverlayFolded { get; set; }
    public bool FollowActiveGame { get; set; } = true;
    public bool AutoOpenOverlayOnGameStart { get; set; } = true;
    public bool ShowBorderlessOverlayHint { get; set; } = true;
    public bool EnableOverlayHotkeys { get; set; }
    public string ToggleOverlayHotkey { get; set; } = "Ctrl+Alt+O";
    public string ClickThroughHotkey { get; set; } = "Ctrl+Alt+P";

    // Optional separate overlay window for collectible checklists.
    public bool SeparateChecklistOverlay { get; set; }
    public int? ChecklistOverlayX { get; set; }
    public int? ChecklistOverlayY { get; set; }
    public int ChecklistOverlayWidth { get; set; } = 320;
    public int ChecklistOverlayHeight { get; set; } = 360;
    public double ChecklistOverlayOpacity { get; set; } = DefaultOverlayOpacity;
    public bool ChecklistOverlayLocked { get; set; }
    public bool ChecklistOverlayFolded { get; set; }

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
