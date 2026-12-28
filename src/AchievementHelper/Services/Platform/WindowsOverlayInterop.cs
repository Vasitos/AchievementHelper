using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AchievementHelper.Services.Platform;

/// <summary>
/// Click-through with extended window styles (only touched when explicitly enabled) and global shortcuts
/// registered directly on the real application window handle (<c>HWND</c>) via Avalonia's WndProc hook.
/// No hidden background threads or <c>GetMessage</c> loops are created.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsOverlayInterop : IOverlayInterop
{
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x20;
    private const long WsExToolWindow = 0x80;
    private const long WsExLayered = 0x80000;
    private const uint ModNoRepeat = 0x4000;
    private const uint LwaAlpha = 0x2;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpFrameChanged = 0x0020;

    private readonly Dictionary<int, (IntPtr WindowHandle, Action Callback)> _hotkeys = [];
    private readonly HashSet<IntPtr> _layeredByUs = [];
    private readonly object _gate = new();

    public bool SupportsGlobalHotkeys => true;

    public bool SetClickThrough(IntPtr windowHandle, bool enabled)
    {
        if (windowHandle == IntPtr.Zero)
            return false;

        var style = GetWindowLongPtr(windowHandle, GwlExStyle).ToInt64();
        var addedLayeredNow = false;
        if (enabled)
        {
            if ((style & WsExLayered) == 0)
            {
                lock (_gate)
                    _layeredByUs.Add(windowHandle);
                style |= WsExLayered;
                addedLayeredNow = true;
            }

            style |= WsExTransparent;
        }
        else
        {
            style &= ~WsExTransparent;
            bool addedLayered;
            lock (_gate)
                addedLayered = _layeredByUs.Remove(windowHandle);
            if (addedLayered)
                style &= ~WsExLayered;
        }

        SetWindowLongPtr(windowHandle, GwlExStyle, new IntPtr(style | WsExToolWindow));
        if (addedLayeredNow)
            SetLayeredWindowAttributes(windowHandle, 0, 255, LwaAlpha);
        SetWindowPos(windowHandle, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpFrameChanged);
        return (GetWindowLongPtr(windowHandle, GwlExStyle).ToInt64() & WsExTransparent) == (enabled ? WsExTransparent : 0);
    }

    public bool TryRegisterHotkey(IntPtr windowHandle, int id, string gesture, Action onPressed)
    {
        if (windowHandle == IntPtr.Zero || !OverlayHotkey.TryParse(gesture, out var parsed))
            return false;

        if (!RegisterHotKey(windowHandle, id, parsed.Modifiers | ModNoRepeat, parsed.Key))
            return false;

        lock (_gate)
            _hotkeys[id] = (windowHandle, onPressed);
        return true;
    }

    public bool HandleHotkeyMessage(int id)
    {
        Action? callback;
        lock (_gate)
            callback = _hotkeys.TryGetValue(id, out var entry) ? entry.Callback : null;

        if (callback is null)
            return false;

        try
        {
            callback();
        }
        catch
        {
            // A failing handler must not crash the window message loop.
        }

        return true;
    }

    public void UnregisterAll(IntPtr windowHandle)
    {
        List<(int Id, IntPtr Handle)> entries;
        lock (_gate)
        {
            entries = _hotkeys.Select(kv => (kv.Key, kv.Value.WindowHandle)).ToList();
            _hotkeys.Clear();
        }

        foreach (var (id, handle) in entries)
        {
            var target = handle != IntPtr.Zero ? handle : windowHandle;
            if (target != IntPtr.Zero)
                UnregisterHotKey(target, id);
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr window, uint colorKey, byte alpha, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
