using System.IO;
using System.Text.Json;
using AchievementHelper.Models;

namespace AchievementHelper.Services;

/// <summary>
/// Persists application settings and extracted achievement guides locally in %LOCALAPPDATA%\AchievementHelper.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _baseDir;
    private readonly string _settingsPath;
    private readonly string _guidesCachePath;
    private readonly string _libraryCachePath;
    private readonly string _notesPath;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public SettingsService(string? customBaseDirectory = null)
    {
        _baseDir = customBaseDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AchievementHelper");
        _settingsPath = Path.Combine(_baseDir, "settings.json");
        _guidesCachePath = Path.Combine(_baseDir, "guides_cache.json");
        _libraryCachePath = Path.Combine(_baseDir, "library_cache.json");
        _notesPath = Path.Combine(_baseDir, "achievement_notes.json");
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
            settings.SteamApiKey = SecretProtector.Unprotect(settings.SteamApiKey);
            settings.GeminiApiKey = SecretProtector.Unprotect(settings.GeminiApiKey);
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

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_baseDir);
            var toStore = new AppSettings
            {
                SteamProfileInput = settings.SteamProfileInput,
                SteamApiKey = SecretProtector.Protect(settings.SteamApiKey),
                LastSelectedAppId = settings.LastSelectedAppId,
                LastSelectedGameName = settings.LastSelectedGameName,
                AiProvider = settings.AiProvider,
                GeminiApiKey = SecretProtector.Protect(settings.GeminiApiKey),
                GeminiModel = settings.GeminiModel,
                OllamaEndpoint = settings.OllamaEndpoint,
                OllamaModel = settings.OllamaModel
            };
            var json = JsonSerializer.Serialize(toStore, JsonOptions);
            await File.WriteAllTextAsync(_settingsPath, json, ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<Dictionary<string, AchievementGuide>> LoadGuidesCacheAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_guidesCachePath))
                return new Dictionary<string, AchievementGuide>(StringComparer.OrdinalIgnoreCase);

            var json = await File.ReadAllTextAsync(_guidesCachePath, ct).ConfigureAwait(false);
            var dict = JsonSerializer.Deserialize<Dictionary<string, AchievementGuide>>(json, JsonOptions);
            return dict is null
                ? new Dictionary<string, AchievementGuide>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, AchievementGuide>(dict, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, AchievementGuide>(StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveGuideToCacheAsync(int appId, AchievementGuide guide, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_baseDir);
            Dictionary<string, AchievementGuide> cache;
            if (File.Exists(_guidesCachePath))
            {
                try
                {
                    var existing = await File.ReadAllTextAsync(_guidesCachePath, ct).ConfigureAwait(false);
                    cache = JsonSerializer.Deserialize<Dictionary<string, AchievementGuide>>(existing, JsonOptions)
                        ?? new Dictionary<string, AchievementGuide>(StringComparer.OrdinalIgnoreCase);
                }
                catch
                {
                    cache = new Dictionary<string, AchievementGuide>(StringComparer.OrdinalIgnoreCase);
                }
            }
            else
            {
                cache = new Dictionary<string, AchievementGuide>(StringComparer.OrdinalIgnoreCase);
            }

            var key = BuildCacheKey(appId, guide.AchievementApiName);
            cache[key] = guide;

            var json = JsonSerializer.Serialize(cache, JsonOptions);
            await File.WriteAllTextAsync(_guidesCachePath, json, ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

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
            Directory.CreateDirectory(_baseDir);
            var json = JsonSerializer.Serialize(games, JsonOptions);
            await File.WriteAllTextAsync(_libraryCachePath, json, ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<Dictionary<string, AchievementNote>> LoadNotesAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_notesPath))
                return new Dictionary<string, AchievementNote>(StringComparer.OrdinalIgnoreCase);

            var json = await File.ReadAllTextAsync(_notesPath, ct).ConfigureAwait(false);
            var dict = JsonSerializer.Deserialize<Dictionary<string, AchievementNote>>(json, JsonOptions);
            return dict is null
                ? new Dictionary<string, AchievementNote>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, AchievementNote>(dict, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, AchievementNote>(StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveNoteAsync(int appId, string achievementApiName, AchievementNote note, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_baseDir);
            Dictionary<string, AchievementNote> notes;
            if (File.Exists(_notesPath))
            {
                try
                {
                    var existing = await File.ReadAllTextAsync(_notesPath, ct).ConfigureAwait(false);
                    notes = JsonSerializer.Deserialize<Dictionary<string, AchievementNote>>(existing, JsonOptions)
                        ?? new Dictionary<string, AchievementNote>(StringComparer.OrdinalIgnoreCase);
                }
                catch
                {
                    notes = new Dictionary<string, AchievementNote>(StringComparer.OrdinalIgnoreCase);
                }
            }
            else
            {
                notes = new Dictionary<string, AchievementNote>(StringComparer.OrdinalIgnoreCase);
            }

            var key = BuildCacheKey(appId, achievementApiName);
            if (!note.IsPinned && string.IsNullOrWhiteSpace(note.Tag))
                notes.Remove(key);
            else
                notes[key] = note;

            var json = JsonSerializer.Serialize(notes, JsonOptions);
            await File.WriteAllTextAsync(_notesPath, json, ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public static string BuildCacheKey(int appId, string achievementApiName) =>
        $"{appId}:{achievementApiName.Trim()}";

    public async Task ClearAllDataAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var path in new[] { _settingsPath, _guidesCachePath, _libraryCachePath, _notesPath })
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }
}
