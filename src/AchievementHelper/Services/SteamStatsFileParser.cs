using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using AchievementHelper.Localization;
using AchievementHelper.Models;

namespace AchievementHelper.Services;

/// <summary>
/// Reads the achievements that the Steam client keeps in appcache/stats, in Valve's binary KeyValues format.
/// The format is not documented, so any unexpected content throws <see cref="InvalidDataException"/>.
/// </summary>
public static class SteamStatsFileParser
{
    private const int MaxDepth = 32;

    /// <param name="schema">UserGameStatsSchema_{appId}.bin: every achievement of the game.</param>
    /// <param name="userStats">UserGameStats_{accountId}_{appId}.bin: what the account has unlocked.</param>
    public static List<AchievementItem> ParseAchievements(byte[] schema, byte[] userStats, int appId)
    {
        var items = new List<AchievementItem>();
        var stats = Child(Read(schema).Values.OfType<Dictionary<string, object>>().FirstOrDefault(), "stats");
        var user = Child(Read(userStats), "cache") ?? throw new InvalidDataException("Missing user stats.");
        if (stats is null)
            return items;

        foreach (var (statId, stat) in stats)
        {
            // One stat holds up to 32 achievements, one per bit.
            if (Child(stat as Dictionary<string, object>, "bits") is not { } bits)
                continue;

            var userStat = Child(user, statId);
            var unlockedBits = Number(userStat, "data");
            var times = Child(userStat, "AchievementTimes");
            foreach (var (bit, value) in bits)
            {
                if (value is not Dictionary<string, object> achievement ||
                    !int.TryParse(bit, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index > 31 ||
                    achievement.GetValueOrDefault("name") is not string { Length: > 0 } apiName)
                    continue;

                var display = Child(achievement, "display");
                var unlocked = ((unlockedBits >> index) & 1) == 1;
                var hidden = Number(display, "hidden") == 1;
                var unlockTime = Number(times, bit);
                var english = Text(display, "name", "english");
                var name = FirstText(Text(display, "name", L.SteamLanguage), Latam(display, "name"), english, apiName);
                items.Add(new AchievementItem
                {
                    ApiName = apiName,
                    DisplayName = name,
                    DisplayNameEnglish = FirstText(english, name),
                    // Steam also keeps the text of secret achievements. The other sources never show it before unlocking.
                    Description = hidden && !unlocked
                        ? string.Empty
                        : FirstText(Text(display, "desc", L.SteamLanguage), Latam(display, "desc"), Text(display, "desc", "english")),
                    IsHidden = hidden,
                    IsUnlocked = unlocked,
                    UnlockTime = unlocked && unlockTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(unlockTime) : null,
                    IconUrl = IconUrl(appId, display, "icon"),
                    IconGrayUrl = IconUrl(appId, display, "icon_gray")
                });
            }
        }

        return items;
    }

    private static Dictionary<string, object> Read(byte[] data)
    {
        int position = 0;
        return ReadNode(data, ref position, 0);
    }

    private static Dictionary<string, object> ReadNode(byte[] data, ref int position, int depth)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("Too many nested nodes.");

        var node = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var type = Take(data, ref position, 1)[0];
            if (type is 8 or 11)
                return node;

            var key = ReadString(data, ref position);
            node[key] = type switch
            {
                0 => ReadNode(data, ref position, depth + 1),
                1 => ReadString(data, ref position),
                2 or 4 or 6 => (long)BinaryPrimitives.ReadInt32LittleEndian(Take(data, ref position, 4)),
                3 => BinaryPrimitives.ReadSingleLittleEndian(Take(data, ref position, 4)),
                7 or 10 => BinaryPrimitives.ReadInt64LittleEndian(Take(data, ref position, 8)),
                _ => throw new InvalidDataException($"Unknown value type {type}.")
            };
        }
    }

    private static ReadOnlySpan<byte> Take(byte[] data, ref int position, int count)
    {
        if (position + count > data.Length)
            throw new InvalidDataException("The file is cut.");
        position += count;
        return data.AsSpan(position - count, count);
    }

    private static string ReadString(byte[] data, ref int position)
    {
        var length = data.AsSpan(position).IndexOf((byte)0);
        if (length < 0)
            throw new InvalidDataException("The file is cut.");
        var text = Encoding.UTF8.GetString(data, position, length);
        position += length + 1;
        return text;
    }

    private static Dictionary<string, object>? Child(Dictionary<string, object>? node, string key) =>
        node?.GetValueOrDefault(key) as Dictionary<string, object>;

    private static long Number(Dictionary<string, object>? node, string key) => node?.GetValueOrDefault(key) switch
    {
        long number => number,
        string text when long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number) => number,
        _ => 0
    };

    /// <summary>A text is a list of languages, or a single string in games that are not translated.</summary>
    private static string Text(Dictionary<string, object>? display, string key, string language) =>
        display?.GetValueOrDefault(key) switch
        {
            string text => text.Trim(),
            Dictionary<string, object> languages => (languages.GetValueOrDefault(language) as string)?.Trim() ?? string.Empty,
            _ => string.Empty
        };

    private static string Latam(Dictionary<string, object>? display, string key) =>
        L.Language == L.Spanish ? Text(display, key, "latam") : string.Empty;

    private static string FirstText(params string[] texts) => texts.FirstOrDefault(t => t.Length > 0) ?? string.Empty;

    private static string IconUrl(int appId, Dictionary<string, object>? display, string key) =>
        display?.GetValueOrDefault(key) is string { Length: > 0 } file
            ? $"https://cdn.cloudflare.steamstatic.com/steamcommunity/public/images/apps/{appId}/{Uri.EscapeDataString(file)}"
            : string.Empty;
}
