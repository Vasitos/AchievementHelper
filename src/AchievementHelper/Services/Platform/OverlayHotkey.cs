namespace AchievementHelper.Services.Platform;

/// <summary>
/// Reads gestures such as "Ctrl+Alt+O" into the modifier flags and virtual-key code that Windows uses.
/// </summary>
public static class OverlayHotkey
{
    public const uint Alt = 1;
    public const uint Ctrl = 2;
    public const uint Shift = 4;
    public const uint Win = 8;

    public static bool TryParse(string? gesture, out (uint Modifiers, uint Key) parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(gesture))
            return false;

        uint modifiers = 0;
        uint key = 0;
        foreach (var raw in gesture.Split('+'))
        {
            var token = raw.Trim();
            switch (token.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL":
                    modifiers |= Ctrl;
                    continue;
                case "ALT":
                    modifiers |= Alt;
                    continue;
                case "SHIFT":
                    modifiers |= Shift;
                    continue;
                case "WIN" or "META" or "SUPER":
                    modifiers |= Win;
                    continue;
            }

            if (key != 0 || !TryParseKey(token, out key))
                return false;
        }

        if (modifiers == 0 || key == 0)
            return false;
        parsed = (modifiers, key);
        return true;
    }

    private static bool TryParseKey(string token, out uint key)
    {
        key = 0;
        if (token.Length == 1 && char.IsAsciiLetterOrDigit(token[0]))
        {
            key = char.ToUpperInvariant(token[0]);
            return true;
        }

        if (token.Length is 2 or 3 && (token[0] is 'F' or 'f') && int.TryParse(token.AsSpan(1), out var n) && n is >= 1 and <= 12)
        {
            key = (uint)(0x6F + n);
            return true;
        }

        return false;
    }
}
