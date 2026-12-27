using AchievementHelper.Models;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace AchievementHelper.Services;

public enum SteamInputKind
{
    Invalid,
    SteamId64,
    VanityName
}

public readonly record struct ParsedSteamIdentity(SteamInputKind Kind, string Value);

/// <summary>
/// Pure parser for SteamID64, Steam Community profile URLs, vanity names, and profile XML responses.
/// </summary>
public static partial class SteamIdentityResolver
{
    [GeneratedRegex(@"^7656\d{13}$", RegexOptions.CultureInvariant)]
    private static partial Regex SteamId64Regex();

    [GeneratedRegex(@"steamcommunity\.com/profiles/(\d{17})(?:[/?#]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProfileUrlRegex();

    [GeneratedRegex(@"steamcommunity\.com/id/([^/?#]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VanityUrlRegex();

    public static ParsedSteamIdentity ParseProfileInput(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return new ParsedSteamIdentity(SteamInputKind.Invalid, string.Empty);

        var trimmed = input.Trim();

        if (SteamId64Regex().IsMatch(trimmed))
            return new ParsedSteamIdentity(SteamInputKind.SteamId64, trimmed);

        var profileMatch = ProfileUrlRegex().Match(trimmed);
        if (profileMatch.Success && SteamId64Regex().IsMatch(profileMatch.Groups[1].Value))
            return new ParsedSteamIdentity(SteamInputKind.SteamId64, profileMatch.Groups[1].Value);

        var vanityMatch = VanityUrlRegex().Match(trimmed);
        if (vanityMatch.Success)
        {
            var vanity = Uri.UnescapeDataString(vanityMatch.Groups[1].Value.Trim());
            return string.IsNullOrWhiteSpace(vanity)
                ? new ParsedSteamIdentity(SteamInputKind.Invalid, string.Empty)
                : new ParsedSteamIdentity(SteamInputKind.VanityName, vanity);
        }

        // Raw vanity / custom URL slug
        var cleanVanity = trimmed.Trim('/');
        if (cleanVanity.Contains('/') || cleanVanity.Contains(' '))
            return new ParsedSteamIdentity(SteamInputKind.Invalid, string.Empty);

        return new ParsedSteamIdentity(SteamInputKind.VanityName, cleanVanity);
    }

    /// <summary>Public name and picture. Steam gives both even when the profile is private.</summary>
    public static SteamAccount? ParseProfileXml(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml) || ExtractSteamId64FromProfileXml(xml) is not { } id)
            return null;

        var profile = SteamApiParser.ParseXmlSanitized(xml).Root!;
        var name = profile.Element("steamID")?.Value.Trim();
        return string.IsNullOrEmpty(name) ? null : new SteamAccount(id, name, profile.Element("avatarMedium")?.Value.Trim() ?? string.Empty);
    }

    public static string? ExtractSteamId64FromProfileXml(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
            return null;

        try
        {
            var doc = SteamApiParser.ParseXmlSanitized(xml);
            var id = doc.Root?.Element("steamID64")?.Value.Trim();
            return !string.IsNullOrWhiteSpace(id) && SteamId64Regex().IsMatch(id) ? id : null;
        }
        catch
        {
            return null;
        }
    }
}
