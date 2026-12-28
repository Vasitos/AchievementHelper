namespace AchievementHelper.Services.Platform;

/// <summary>
/// Linux has no portable way to catch a shortcut while a game has the focus, or to let clicks through. The overlay is then a normal always-on-top window.
/// </summary>
public sealed class LinuxOverlayInterop : IOverlayInterop
{
    public bool SupportsGlobalHotkeys => false;

    public bool SetClickThrough(IntPtr windowHandle, bool enabled) => false;

    public bool TryRegisterHotkey(IntPtr windowHandle, int id, string gesture, Action onPressed) => false;

    public void UnregisterAll(IntPtr windowHandle)
    {
    }
}
