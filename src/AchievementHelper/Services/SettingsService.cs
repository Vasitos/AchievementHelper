using System.IO;
using System.Text.Json;
using AchievementHelper.Models;
using AchievementHelper.Services.Platform;

namespace AchievementHelper.Services;

/// <summary>
/// Persists application settings and extracted achievement guides locally in <see cref="AppPaths.DataDirectory"/>.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private const string TemporarySuffix = ".tmp";
    private const string BackupSuffix = ".bak";

    private readonly string _baseDir;
    private readonly string _settingsPath;
    private readonly string _guidesCachePath;
    private readonly string _libraryCachePath;
    private readonly string _notesPath;
    private readonly string _checklistsPath;
    private readonly string _gameNotesPath;
    private readonly ISecretProtector _secrets;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    // Stored keys that could not be decrypted, for example because the user dismissed the keyring prompt.
    private string _unreadableSteamKey = string.Empty;
    private string _unreadableGeminiKey = string.Empty;
    private string _unreadableOpenRouterKey = string.Empty;
    private string _unreadableOpenAiKey = string.Empty;

    public SettingsService(string? customBaseDirectory = null, ISecretProtector? secrets = null)
    {
        _secrets = secrets ?? PlatformServices.Create().Secrets;
        _baseDir = customBaseDirectory ?? AppPaths.DataDirectory;
        _settingsPath = Path.Combine(_baseDir, "settings.json");
        _guidesCachePath = Path.Combine(_baseDir, "guides_cache.json");
        _libraryCachePath = Path.Combine(_baseDir, "library_cache.json");
        _notesPath = Path.Combine(_baseDir, "achievement_notes.json");
        _checklistsPath = Path.Combine(_baseDir, "checklists.json");
        _gameNotesPath = Path.Combine(_baseDir, "game_notes.json");
    }

    /// <summary>Only the language, which is needed before the first window opens.</summary>
    public string ReadLanguage()
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath), JsonOptions)?.Language ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public async Task<AppSettings> LoadSettingsAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_settingsPath))
                return new AppSettings();

            var json = await File.ReadAllTextAsync(_settingsPath, ct).ConfigureAwait(false);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            (settings.SteamApiKey, _unreadableSteamKey) = ReadSecret(settings.SteamApiKey);
            (settings.GeminiApiKey, _unreadableGeminiKey) = ReadSecret(settings.GeminiApiKey);
            (settings.OpenRouterApiKey, _unreadableOpenRouterKey) = ReadSecret(settings.OpenRouterApiKey);
            (settings.OpenAiApiKey, _unreadableOpenAiKey) = ReadSecret(settings.OpenAiApiKey);
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    /// <summary>False if a key could not be encrypted. Then nothing is written, and the file keeps what it had.</summary>
    public async Task<bool> SaveSettingsAsync(AppSettings settings, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            AppPaths.CreatePrivateDirectory(_baseDir);
            // The keyring may wait for the user to unlock it, so this must not run on the UI thread.
            string steamKey, geminiKey, openRouterKey, openAiKey;
            try
            {
                (steamKey, geminiKey, openRouterKey, openAiKey) = await Task.Run(() => (
                    WriteSecret(settings.SteamApiKey, ref _unreadableSteamKey),
                    WriteSecret(settings.GeminiApiKey, ref _unreadableGeminiKey),
                    WriteSecret(settings.OpenRouterApiKey, ref _unreadableOpenRouterKey),
                    WriteSecret(settings.OpenAiApiKey, ref _unreadableOpenAiKey)), ct).ConfigureAwait(false);
            }
            catch when (!ct.IsCancellationRequested)
            {
                return false;
            }
            var toStore = new AppSettings
            {
                SteamProfileInput = settings.SteamProfileInput,
                SteamApiKey = steamKey,
                LastSelectedAppId = settings.LastSelectedAppId,
                LastSelectedGameName = settings.LastSelectedGameName,
                Language = settings.Language,
                AutoUpdate = settings.AutoUpdate,
                AiProvider = settings.AiProvider,
                GeminiApiKey = geminiKey,
                GeminiModel = settings.GeminiModel,
                OpenRouterApiKey = openRouterKey,
                OpenRouterModel = settings.OpenRouterModel,
                OpenAiEndpoint = settings.OpenAiEndpoint,
                OpenAiApiKey = openAiKey,
                OpenAiModel = settings.OpenAiModel,
                OllamaEndpoint = settings.OllamaEndpoint,
                OllamaModel = settings.OllamaModel,
                OverlayX = settings.OverlayX,
                OverlayY = settings.OverlayY,
                OverlayWidth = settings.OverlayWidth,
                OverlayHeight = settings.OverlayHeight,
                OverlayOpacity = settings.OverlayOpacity,
                OverlayMode = settings.OverlayMode,
                OverlayClickThrough = settings.OverlayClickThrough,
                OverlayLocked = settings.OverlayLocked,
                OverlayFolded = settings.OverlayFolded,
                FollowActiveGame = settings.FollowActiveGame,
                AutoOpenOverlayOnGameStart = settings.AutoOpenOverlayOnGameStart,
                ShowBorderlessOverlayHint = settings.ShowBorderlessOverlayHint,
                EnableOverlayHotkeys = settings.EnableOverlayHotkeys,
                ToggleOverlayHotkey = settings.ToggleOverlayHotkey,
                ClickThroughHotkey = settings.ClickThroughHotkey,
                SeparateChecklistOverlay = settings.SeparateChecklistOverlay,
                ChecklistOverlayX = settings.ChecklistOverlayX,
                ChecklistOverlayY = settings.ChecklistOverlayY,
                ChecklistOverlayWidth = settings.ChecklistOverlayWidth,
                ChecklistOverlayHeight = settings.ChecklistOverlayHeight,
                ChecklistOverlayOpacity = settings.ChecklistOverlayOpacity,
                ChecklistOverlayLocked = settings.ChecklistOverlayLocked,
                ChecklistOverlayFolded = settings.ChecklistOverlayFolded
            };
            var json = JsonSerializer.Serialize(toStore, JsonOptions);
            await WriteFileAsync(_settingsPath, json, ct).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private (string Value, string Unreadable) ReadSecret(string? stored)
    {
        var value = _secrets.Unprotect(stored);
        return (value, value.Length == 0 ? stored ?? string.Empty : string.Empty);
    }

    // Saving with an empty field must not erase a key that is only unreadable right now.
    private string WriteSecret(string value, ref string unreadable)
    {
        if (string.IsNullOrWhiteSpace(value))
            return unreadable;

        var stored = _secrets.Protect(value);
        unreadable = string.Empty;
        return stored;
    }

    public Task<Dictionary<string, AchievementGuide>> LoadGuidesCacheAsync(CancellationToken ct = default) =>
        LoadEntriesAsync<AchievementGuide>(_guidesCachePath, ct);

    public Task SaveGuideToCacheAsync(int appId, AchievementGuide guide, CancellationToken ct = default) =>
        UpdateEntriesAsync<AchievementGuide>(_guidesCachePath, guides => guides[BuildCacheKey(appId, guide.AchievementApiName)] = guide, ct);

    public async Task<List<SteamGame>> LoadLibraryCacheAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_libraryCachePath))
                return new List<SteamGame>();

            var json = await File.ReadAllTextAsync(_libraryCachePath, ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<List<SteamGame>>(json, JsonOptions) ?? new List<SteamGame>();
        }
        catch
        {
            return new List<SteamGame>();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveLibraryCacheAsync(IReadOnlyCollection<SteamGame> games, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            AppPaths.CreatePrivateDirectory(_baseDir);
            var json = JsonSerializer.Serialize(games, JsonOptions);
            await WriteFileAsync(_libraryCachePath, json, ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public Task<Dictionary<string, AchievementNote>> LoadNotesAsync(CancellationToken ct = default) =>
        LoadEntriesAsync<AchievementNote>(_notesPath, ct);

    public Task SaveNoteAsync(int appId, string achievementApiName, AchievementNote note, CancellationToken ct = default) =>
        UpdateEntriesAsync<AchievementNote>(_notesPath, notes =>
        {
            var key = BuildCacheKey(appId, achievementApiName);
            if (!note.IsPinned && string.IsNullOrWhiteSpace(note.Tag))
                notes.Remove(key);
            else
                notes[key] = note;
        }, ct);

    public Task<Dictionary<string, CollectibleChecklist>> LoadChecklistsAsync(CancellationToken ct = default) =>
        LoadEntriesAsync<CollectibleChecklist>(_checklistsPath, ct);

    public Task SaveChecklistAsync(CollectibleChecklist list, CancellationToken ct = default) =>
        UpdateEntriesAsync<CollectibleChecklist>(_checklistsPath, checklists =>
        {
            checklists[BuildCacheKey(list.AppId, list.AchievementApiName)] = list;
        }, ct);

    public Task<Dictionary<string, string>> LoadGameNotesAsync(CancellationToken ct = default) =>
        LoadEntriesAsync<string>(_gameNotesPath, ct);

    public Task SaveGameNoteAsync(int appId, string content, CancellationToken ct = default) =>
        UpdateEntriesAsync<string>(_gameNotesPath, notes =>
        {
            var key = appId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(content))
                notes.Remove(key);
            else
                notes[key] = content;
        }, ct);

    private async Task<Dictionary<string, T>> LoadEntriesAsync<T>(string path, CancellationToken ct)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ReadEntriesAsync<T>(path, ct).ConfigureAwait(false);
        }
        catch when (!ct.IsCancellationRequested)
        {
            return new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task UpdateEntriesAsync<T>(string path, Action<Dictionary<string, T>> change, CancellationToken ct)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            AppPaths.CreatePrivateDirectory(_baseDir);
            Dictionary<string, T> entries;
            try
            {
                entries = await ReadEntriesAsync<T>(path, ct).ConfigureAwait(false);
            }
            catch when (!ct.IsCancellationRequested)
            {
                // Starts again, but what the user had stays in the copy.
                File.Move(path, path + BackupSuffix, overwrite: true);
                entries = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
            }

            change(entries);
            await WriteFileAsync(path, JsonSerializer.Serialize(entries, JsonOptions), ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private static async Task<Dictionary<string, T>> ReadEntriesAsync<T>(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
            return new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);

        var json = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
        return new Dictionary<string, T>(JsonSerializer.Deserialize<Dictionary<string, T>>(json, JsonOptions) ?? [], StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Writes a new file and then replaces the old one, so closing the app halfway cannot damage it.</summary>
    private static async Task WriteFileAsync(string path, string text, CancellationToken ct)
    {
        var temporary = path + TemporarySuffix;
        await File.WriteAllTextAsync(temporary, text, ct).ConfigureAwait(false);
        AppPaths.RestrictToOwner(temporary);
        File.Move(temporary, path, overwrite: true);
    }

    public static string BuildCacheKey(int appId, string achievementApiName) =>
        $"{appId}:{achievementApiName.Trim()}";

    public async Task ClearAllDataAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(_baseDir))
                return;
            foreach (var path in new[] { _settingsPath, _guidesCachePath, _libraryCachePath, _notesPath, _checklistsPath, _gameNotesPath })
            {
                foreach (var suffix in new[] { string.Empty, TemporarySuffix, BackupSuffix })
                    File.Delete(path + suffix);
            }
            _unreadableSteamKey = _unreadableGeminiKey = _unreadableOpenRouterKey = _unreadableOpenAiKey = string.Empty;
        }
        finally
        {
            _ioLock.Release();
        }
    }
}
