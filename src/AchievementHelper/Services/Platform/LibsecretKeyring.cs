using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace AchievementHelper.Services.Platform;

/// <summary>
/// Stores the encryption key in the Secret Service keyring (GNOME Keyring, KWallet, KeePassXC) through libsecret.
/// </summary>
public sealed class LibsecretKeyring : IKeyring
{
    private const string Secret = "libsecret-1.so.0";
    private const string GLib = "libglib-2.0.so.0";
    private const string AttributeName = "application";
    private const string AttributeValue = "achievement-helper";

    // SecretSchema: name, flags, 32 attributes of { name, type }, one reserved int and seven reserved pointers.
    private static readonly int SchemaSize = nint.Size * (2 + 32 * 2 + 1 + 7);

    [DllImport(Secret)]
    private static extern nint secret_password_lookupv_sync(nint schema, nint attributes, nint cancellable, out nint error);

    [DllImport(Secret)]
    private static extern int secret_password_storev_sync(
        nint schema,
        nint attributes,
        nint collection,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string label,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string password,
        nint cancellable,
        out nint error);

    [DllImport(Secret)]
    private static extern void secret_password_free(nint password);

    [DllImport(GLib)]
    private static extern nint g_hash_table_new(nint hashFunc, nint equalFunc);

    [DllImport(GLib)]
    private static extern int g_hash_table_insert(nint table, nint key, nint value);

    [DllImport(GLib)]
    private static extern void g_hash_table_unref(nint table);

    [DllImport(GLib)]
    private static extern void g_error_free(nint error);

    public byte[]? GetKey(bool create)
    {
        nint schema = 0, name = 0, value = 0, table = 0;
        try
        {
            var glib = NativeLibrary.Load(GLib);
            name = Marshal.StringToCoTaskMemUTF8(AttributeName);
            value = Marshal.StringToCoTaskMemUTF8(AttributeValue);
            schema = Marshal.AllocCoTaskMem(SchemaSize);
            Marshal.Copy(new byte[SchemaSize], 0, schema, SchemaSize);
            Marshal.WriteIntPtr(schema, 0, value);
            Marshal.WriteIntPtr(schema, nint.Size * 2, name); // Attribute type 0 is a string.
            table = g_hash_table_new(NativeLibrary.GetExport(glib, "g_str_hash"), NativeLibrary.GetExport(glib, "g_str_equal"));
            g_hash_table_insert(table, name, value);

            var stored = secret_password_lookupv_sync(schema, table, 0, out var error);
            if (Failed(error))
                return null;

            if (stored != 0)
            {
                var text = Marshal.PtrToStringUTF8(stored)!;
                secret_password_free(stored);
                return Convert.FromBase64String(text);
            }

            if (!create)
                return null;

            var key = RandomNumberGenerator.GetBytes(32);
            var saved = secret_password_storev_sync(schema, table, 0, "Achievement Helper", Convert.ToBase64String(key), 0, out error);
            return !Failed(error) && saved != 0 ? key : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or FormatException)
        {
            return null;
        }
        finally
        {
            if (table != 0)
                g_hash_table_unref(table);
            Marshal.FreeCoTaskMem(schema);
            Marshal.FreeCoTaskMem(name);
            Marshal.FreeCoTaskMem(value);
        }
    }

    private static bool Failed(nint error)
    {
        if (error == 0)
            return false;
        g_error_free(error);
        return true;
    }
}
