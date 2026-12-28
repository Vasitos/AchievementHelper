namespace AchievementHelper.Services.Platform;

/// <summary>
/// What the overlay needs from the window system: letting clicks pass through it and global shortcuts.
/// </summary>
public interface IOverlayInterop
{
    /// <summary>False when the system cannot register shortcuts that work while a game has the focus.</summary>
    bool SupportsGlobalHotkeys { get; }

    /// <summary>Lets the mouse go through the window to the game. False if the system cannot do it.</summary>
    bool SetClickThrough(IntPtr windowHandle, bool enabled);

    /// <summary>
    /// Registers a shortcut such as "Ctrl+Alt+O" on the given real window handle (no hidden background threads).
    /// False if it is invalid, taken by another program, or unsupported.
    /// </summary>
    bool TryRegisterHotkey(IntPtr windowHandle, int id, string gesture, Action onPressed);

    /// <summary>Dispatches a WM_HOTKEY message received by the host window's WndProc. Returns true if handled.</summary>
    bool HandleHotkeyMessage(int id) => false;

    /// <summary>Releases every shortcut registered through this object.</summary>
    void UnregisterAll(IntPtr windowHandle);
}
