using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AchievementHelper.Models;

namespace AchievementHelper.Services;

/// <summary>
/// Resolves DLC ownership from local Steam ownership tickets and tags achievements that belong to a DLC.
/// </summary>
public static partial class DlcAchievementDetector
{
    private static readonly string[] NonContentDlcKeywords =
    [
        "soundtrack",
        "original score",
        "artbook",
        "art book",
        "digital art",
        "wallpaper",
        "skin pack",
        "weapon skin",
        "glove skin",
        "costume pack",
        "cosmetic",
        "avatar",
        "ringtone",
        " ost"
    ];

    [GeneratedRegex(@"(?<![a-z0-9])dlc[\s_\-#]*(\d+)(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex NumberedDlcRegex();

    [GeneratedRegex(@"(?<=[a-z])DLC[\s_\-#]*(\d+)(?!\d)")]
    private static partial Regex CamelCaseNumberedDlcRegex();

    [GeneratedRegex(@"(?<![a-z])dlc\d*(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex GenericDlcRegex();

    [GeneratedRegex(@"(?<=[a-z])DLC\d*(?![a-z])")]
    private static partial Regex CamelCaseGenericDlcRegex();

    /// <summary>
    /// Marks each DLC as owned (<c>true</c>), not owned (<c>false</c>), or unknown (<c>null</c>)
    /// using the AppIDs present in Steam's local <c>apptickets</c> cache.
    /// </summary>
    public static IReadOnlyList<SteamDlcInfo> ResolveOwnership(
        int baseAppId,
        IReadOnlyList<SteamDlcInfo> dlcs,
        IReadOnlySet<int> ownedAppTicketIds)
    {
        if (dlcs.Count == 0)
            return dlcs;

        bool hasBaseTicket = ownedAppTicketIds.Contains(baseAppId);
        var resolved = new List<SteamDlcInfo>(dlcs.Count);
        foreach (var dlc in dlcs)
        {
            bool? isOwned = ownedAppTicketIds.Contains(dlc.AppId)
                ? true
                : (hasBaseTicket ? false : null);
            resolved.Add(dlc with { IsOwned = isOwned });
        }

        return resolved;
    }

    /// <summary>
    /// Annotates each achievement with <see cref="AchievementItem.IsDlc"/>, <see cref="AchievementItem.DlcName"/>,
    /// and <see cref="AchievementItem.IsDlcOwned"/>. Returns <c>true</c> if there is at least one visible DLC achievement to toggle.
    /// </summary>
    public static bool ApplyDlcMetadata(
        string gameName,
        IReadOnlyList<SteamDlcInfo> dlcs,
        IReadOnlyList<AchievementItem> achievements)
    {
        var entries = dlcs
            .OrderBy(d => d.AppId)
            .Select(d => new DlcEntry(d, ExtractShortDlcName(gameName, d.Name), IsContentDlc(d.Name)))
            .ToList();

        // Authoritative exact ApiName -> DLC map (from SteamHunters GetAchievementGroups).
        var exactMap = new Dictionary<string, DlcEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (entry.Info.AchievementApiNames is not { Count: > 0 } apiNames)
                continue;
            foreach (var apiName in apiNames)
                exactMap.TryAdd(apiName, entry);
        }

        bool hasAuthoritativeMap = exactMap.Count > 0;
        var contentEntries = entries.Where(e => e.IsContent).ToList();
        var matchableEntries = (contentEntries.Count > 0 ? contentEntries : entries)
            .Select(e => (Entry: e, NormalizedTitle: NormalizeText(e.ShortName)))
            .Where(x => x.NormalizedTitle.Length >= 4)
            .OrderByDescending(x => x.NormalizedTitle.Length)
            .ToList();

        // Generic DLC ownership when we cannot pinpoint which specific DLC an achievement belongs to:
        // only mark unowned when every content DLC is verified as unowned.
        var ownershipPool = contentEntries.Count > 0 ? contentEntries : entries;
        bool? genericDlcOwned = ownershipPool.Count == 0
            ? null
            : ownershipPool.Any(e => e.Info.IsOwned == true)
                ? true
                : ownershipPool.All(e => e.Info.IsOwned == false)
                    ? false
                    : null;

        foreach (var item in achievements)
        {
            DlcEntry? matched = exactMap.TryGetValue(item.ApiName, out var exact)
                ? exact
                : (hasAuthoritativeMap ? null : MatchSpecificDlc(item, matchableEntries, contentEntries.Count > 0 ? contentEntries : entries));

            if (matched is not null)
            {
                item.IsDlc = true;
                item.DlcName = matched.ShortName;
                item.IsDlcOwned = item.IsUnlocked && matched.Info.IsOwned == false
                    ? true
                    : matched.Info.IsOwned;
                continue;
            }

            bool isManualDlc = string.Equals(item.UserTag, "DLC", StringComparison.OrdinalIgnoreCase);
            if (isManualDlc || (!hasAuthoritativeMap && IsGenericDlcAchievement(item)))
            {
                item.IsDlc = true;
                item.DlcName = "DLC";
                item.IsDlcOwned = item.IsUnlocked && genericDlcOwned == false
                    ? true
                    : genericDlcOwned;
                continue;
            }

            item.IsDlc = false;
            item.DlcName = string.Empty;
            item.IsDlcOwned = null;
        }

        return achievements.Any(a => a.IsDlc && !a.IsUnownedDlc);
    }

    internal static string ExtractShortDlcName(string gameName, string dlcFullName)
    {
        var trimmed = dlcFullName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return trimmed;

        var game = gameName.Trim();
        if (game.Length > 0 && trimmed.StartsWith(game, StringComparison.OrdinalIgnoreCase))
        {
            var rest = trimmed[game.Length..].TrimStart(' ', '-', ':', '–', '—', '|');
            if (rest.Length >= 3)
                return rest.Trim();
        }

        // Also handle "Game Name: Subtitle" when store name uses slightly different punctuation
        var sepIdx = trimmed.IndexOf(" - ", StringComparison.Ordinal);
        if (sepIdx > 0 && sepIdx + 3 < trimmed.Length)
        {
            var after = trimmed[(sepIdx + 3)..].Trim();
            if (after.Length >= 3)
                return after;
        }

        return trimmed;
    }

    private static DlcEntry? MatchSpecificDlc(
        AchievementItem item,
        List<(DlcEntry Entry, string NormalizedTitle)> matchableEntries,
        List<DlcEntry> orderedContentDlcs)
    {
        var combinedRaw = $"{item.DisplayName} {item.DisplayNameEnglish} {item.Description} {item.ApiName}";
        var combinedNorm = NormalizeText(combinedRaw);
        var apiNorm = NormalizeText(item.ApiName);

        foreach (var (entry, normTitle) in matchableEntries)
        {
            if (ContainsPhrase(combinedNorm, normTitle))
                return entry;

            var compactTitle = normTitle.Replace(" ", string.Empty);
            if (compactTitle.Length >= 6 && apiNorm.Replace(" ", string.Empty).Contains(compactTitle, StringComparison.Ordinal))
                return entry;
        }

        // Numbered DLC markers such as "FirstTalkDLC3", "DLC4End", "DLC 2" map to content DLCs in release/AppID order.
        if (orderedContentDlcs.Count > 0)
        {
            var numMatch = NumberedDlcRegex().Match(item.ApiName);
            if (!numMatch.Success)
                numMatch = CamelCaseNumberedDlcRegex().Match(item.ApiName);
            if (!numMatch.Success)
                numMatch = NumberedDlcRegex().Match($"{item.DisplayName} {item.DisplayNameEnglish} {item.Description}");

            if (numMatch.Success &&
                int.TryParse(numMatch.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int index) &&
                index >= 1 && index <= orderedContentDlcs.Count)
            {
                return orderedContentDlcs[index - 1];
            }
        }

        return null;
    }

    private static bool IsGenericDlcAchievement(AchievementItem item)
    {
        if (string.Equals(item.UserTag, "DLC", StringComparison.OrdinalIgnoreCase))
            return true;

        return GenericDlcRegex().IsMatch(item.ApiName) ||
               CamelCaseGenericDlcRegex().IsMatch(item.ApiName) ||
               GenericDlcRegex().IsMatch(item.DisplayName) ||
               GenericDlcRegex().IsMatch(item.DisplayNameEnglish) ||
               GenericDlcRegex().IsMatch(item.Description);
    }

    private static bool IsContentDlc(string name)
    {
        foreach (var kw in NonContentDlcKeywords)
        {
            if (name.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static bool ContainsPhrase(string haystack, string needle)
    {
        int idx = haystack.IndexOf(needle, StringComparison.Ordinal);
        while (idx >= 0)
        {
            bool leftOk = idx == 0 || haystack[idx - 1] == ' ';
            int end = idx + needle.Length;
            bool rightOk = end == haystack.Length || haystack[end] == ' ';
            if (leftOk && rightOk)
                return true;
            idx = haystack.IndexOf(needle, idx + 1, StringComparison.Ordinal);
        }
        return false;
    }

    private static string NormalizeText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var formD = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        bool prevSpace = true;
        foreach (char c in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;

            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
                prevSpace = false;
            }
            else if (!prevSpace)
            {
                sb.Append(' ');
                prevSpace = true;
            }
        }

        return sb.ToString().Trim();
    }

    private sealed record DlcEntry(SteamDlcInfo Info, string ShortName, bool IsContent);
}
