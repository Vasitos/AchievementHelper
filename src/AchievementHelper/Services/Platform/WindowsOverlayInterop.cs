using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AchievementHelper.Services.Platform;

/// <summary>
/// Click-through with the extended window styles, and global shortcuts with <c>RegisterHotKey</c>.
/// Each shortcut lives on its own thread with a message loop, so it does not depend on the UI toolkit.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsOverlayInterop : IOverlayInterop
{
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x20;
    private const long WsExToolWindow = 0x80;
    private const long WsExLayered = 0x80000;
    private const uint ModNoRepeat = 0x4000;
    private const uint WmHotkey = 0x0312;
    private const uint WmQuit = 0x0012;
    private const uint LwaAlpha = 0x2;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpFrameChanged = 0x0020;

    private readonly List<(Thread Thread, uint ThreadId)> _hotkeys = [];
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
            // Mouse clicks only go through a layered window. Remember if the style was ours, to give the window back as it was.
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
        if (!OverlayHotkey.TryParse(gesture, out var parsed))
            return false;

        var registered = false;
        uint threadId = 0;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            threadId = GetCurrentThreadId();
            registered = RegisterHotKey(IntPtr.Zero, id, parsed.Modifiers | ModNoRepeat, parsed.Key);
            ready.Set();
            if (!registered)
                return;
            try
            {
                while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
                {
                    if (message.MessageId == WmHotkey && (int)message.WParam == id)
                    {
                        try
                        {
                            onPressed();
                        }
                        catch
                        {
                            // A failing handler must not end the shortcut.
                        }
                    }
                }
            }
            finally
            {
                UnregisterHotKey(IntPtr.Zero, id);
            }
        })
        { IsBackground = true, Name = $"Overlay hotkey {gesture}" };
        thread.Start();
        ready.Wait();
        if (!registered)
            return false;

        lock (_gate)
            _hotkeys.Add((thread, threadId));
        return true;
    }

    public void UnregisterAll(IntPtr windowHandle)
    {
        List<(Thread Thread, uint ThreadId)> hotkeys;
        lock (_gate)
        {
            hotkeys = [.. _hotkeys];
            _hotkeys.Clear();
        }

        foreach (var (thread, threadId) in hotkeys)
        {
            PostThreadMessage(threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
            thread.Join(500);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr Window;
        public uint MessageId;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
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

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg message, IntPtr window, uint filterMin, uint filterMax);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint threadId, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
