using System.Security.Cryptography;
using System.Text;

namespace AchievementHelper.Services.Platform;

/// <summary>Holds the encryption key in the desktop keyring.</summary>
public interface IKeyring
{
    /// <summary>
    /// Returns the stored key, or null when there is none or no usable keyring. Only pass create when
    /// encrypting: a dismissed unlock prompt also looks like "no key", and a new key would replace the old one.
    /// </summary>
    byte[]? GetKey(bool create);
}

/// <summary>
/// Encrypts API keys with AES-GCM. The encryption key lives in the desktop keyring, or in a file
/// only the user can read when the system has no keyring.
/// </summary>
public sealed class LinuxSecretProtector(IKeyring keyring, string keyFilePath) : ISecretProtector
{
    // The prefix records which key encrypted the value, so losing the keyring never decrypts with the wrong one.
    private const string KeyringPrefix = "keyring:";
    private const string FilePrefix = "keyfile:";
    private const string WindowsPrefix = "dpapi:";
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly Lock _lock = new();
    private byte[]? _keyringKey;
    private byte[]? _fileKey;

    public string Protect(string? plaintext)
    {
        if (string.IsNullOrWhiteSpace(plaintext))
            return string.Empty;

        var trimmed = plaintext.Trim();
        if (HasKnownPrefix(trimmed))
            return trimmed;

        return GetKeyringKey(create: true) is { } key
            ? KeyringPrefix + Encrypt(key, trimmed)
            : FilePrefix + Encrypt(GetFileKey(create: true)!, trimmed);
    }

    public string Unprotect(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
            return string.Empty;

        if (!HasKnownPrefix(stored))
            return stored;

        try
        {
            if (stored.StartsWith(KeyringPrefix, StringComparison.Ordinal))
                return Decrypt(GetKeyringKey(create: false), stored[KeyringPrefix.Length..]);
            if (stored.StartsWith(FilePrefix, StringComparison.Ordinal))
                return Decrypt(GetFileKey(create: false), stored[FilePrefix.Length..]);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            // Damaged value or replaced key: the user has to enter the API key again.
        }

        return string.Empty;
    }

    private static bool HasKnownPrefix(string value) =>
        value.StartsWith(KeyringPrefix, StringComparison.Ordinal) ||
        value.StartsWith(FilePrefix, StringComparison.Ordinal) ||
        value.StartsWith(WindowsPrefix, StringComparison.Ordinal);

    private byte[]? GetKeyringKey(bool create)
    {
        lock (_lock)
            return _keyringKey ??= keyring.GetKey(create) is { Length: KeySize } key ? key : null;
    }

    private byte[]? GetFileKey(bool create)
    {
        lock (_lock)
        {
            if (_fileKey is not null)
                return _fileKey;

            if (File.Exists(keyFilePath))
                return _fileKey = File.ReadAllBytes(keyFilePath);
            if (!create)
                return null;

            AppPaths.CreatePrivateDirectory(Path.GetDirectoryName(keyFilePath)!);
            var key = RandomNumberGenerator.GetBytes(KeySize);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(keyFilePath, options))
                stream.Write(key);
            return _fileKey = key;
        }
    }

    private static string Encrypt(byte[] key, string plaintext)
    {
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var output = new byte[NonceSize + TagSize + plain.Length];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, output.AsSpan(NonceSize + TagSize), output.AsSpan(NonceSize, TagSize));
        return Convert.ToBase64String(output);
    }

    private static string Decrypt(byte[]? key, string base64)
    {
        if (key is null)
            return string.Empty;

        var input = Convert.FromBase64String(base64);
        var plain = new byte[Math.Max(0, input.Length - NonceSize - TagSize)];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(input.AsSpan(0, NonceSize), input.AsSpan(NonceSize + TagSize), input.AsSpan(NonceSize, TagSize), plain);
        return Encoding.UTF8.GetString(plain);
    }
}
