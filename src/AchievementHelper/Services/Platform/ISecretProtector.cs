namespace AchievementHelper.Services.Platform;

/// <summary>
/// Encrypts API keys for the current user before they are written to settings.json.
/// </summary>
public interface ISecretProtector
{
    /// <summary>Returns the text to store. An already protected value is returned unchanged. Throws if it cannot encrypt: the plain text is never returned.</summary>
    string Protect(string? plaintext);

    /// <summary>Returns the original text, or an empty string when it cannot be decrypted.</summary>
    string Unprotect(string? stored);
}
