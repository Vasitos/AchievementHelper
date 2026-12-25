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
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public SettingsService(string? customBaseDirectory = null)
    {
        _baseDir = customBaseDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AchievementHelper");
        _settingsPath = Path.Combine(_baseDir, "settings.json");
        _guidesCachePath = Path.Combine(_baseDir, "guides_cache.json");
    }

    public async Task<AppSettings> LoadSettingsAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_settingsPath))
                return new AppSettings();

            var json = await File.ReadAllTextAsync(_settingsPath, ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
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
            var json = JsonSerializer.Serialize(settings, JsonOptions);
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

    public static string BuildCacheKey(int appId, string achievementApiName) =>
        $"{appId}:{achievementApiName.Trim()}";
}
