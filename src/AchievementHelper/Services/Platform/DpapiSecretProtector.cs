using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace AchievementHelper.Services.Platform;

/// <summary>
/// Encrypts and decrypts sensitive strings (such as Steam/Gemini API keys) per-user using Windows DPAPI.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretProtector : ISecretProtector
{
    private const string Prefix = "dpapi:";

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public nint pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        nint szDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        int dwFlags,
        ref DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        nint ppszDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        int dwFlags,
        ref DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint hMem);

    public string Protect(string? plaintext)
    {
        if (string.IsNullOrWhiteSpace(plaintext))
            return string.Empty;

        var trimmed = plaintext.Trim();
        if (trimmed.StartsWith(Prefix, StringComparison.Ordinal))
            return trimmed;

        var bytes = Encoding.UTF8.GetBytes(trimmed);
        var inBlob = new DataBlob();
        var outBlob = new DataBlob();
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            inBlob.cbData = bytes.Length;
            inBlob.pbData = handle.AddrOfPinnedObject();

            if (!CryptProtectData(ref inBlob, nint.Zero, nint.Zero, nint.Zero, nint.Zero, 0, ref outBlob))
                throw new CryptographicException(Marshal.GetLastWin32Error());

            var protectedBytes = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, protectedBytes, 0, outBlob.cbData);
            return Prefix + Convert.ToBase64String(protectedBytes);
        }
        finally
        {
            handle.Free();
            if (outBlob.pbData != nint.Zero)
                LocalFree(outBlob.pbData);
        }
    }

    public string Unprotect(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
            return string.Empty;

        if (!stored.StartsWith(Prefix, StringComparison.Ordinal))
            return stored;

        var b64 = stored[Prefix.Length..];
        byte[] cipherBytes;
        try
        {
            cipherBytes = Convert.FromBase64String(b64);
        }
        catch
        {
            return string.Empty;
        }

        var inBlob = new DataBlob();
        var outBlob = new DataBlob();
        var handle = GCHandle.Alloc(cipherBytes, GCHandleType.Pinned);
        try
        {
            inBlob.cbData = cipherBytes.Length;
            inBlob.pbData = handle.AddrOfPinnedObject();

            if (!CryptUnprotectData(ref inBlob, nint.Zero, nint.Zero, nint.Zero, nint.Zero, 0, ref outBlob))
                return string.Empty;

            var plainBytes = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, plainBytes, 0, outBlob.cbData);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            handle.Free();
            if (outBlob.pbData != nint.Zero)
                LocalFree(outBlob.pbData);
        }
    }
}
