namespace AchievementHelper.Services;

/// <summary>
/// Keeps the overlay window on a screen the user can see, whatever monitors were connected when it was saved.
/// </summary>
public static class OverlayLayout
{
    public const int MinWidth = 280;
    public const int MinHeight = 240;
    public const int DefaultWidth = 340;
    public const int DefaultHeight = 420;
    public const int ChecklistMinWidth = 260;
    public const int ChecklistMinHeight = 200;
    public const int DefaultChecklistWidth = 320;
    public const int DefaultChecklistHeight = 360;
    public const int FoldedHeight = 46;
    public const double MinOpacity = 0.3;
    public const double DefaultOpacity = 0.85;

    private const int MinVisibleWidth = 80;
    private const int MinVisibleHeight = 40;

    public static (int X, int Y, int Width, int Height) Clamp(
        int? x, int? y, int width, int height, IReadOnlyList<(int X, int Y, int Width, int Height)> screens,
        int minWidth = MinWidth, int minHeight = MinHeight)
    {
        var list = screens.Count > 0 ? screens : [(0, 0, 1920, 1080)];
        var first = list[0];

        (int X, int Y, int Width, int Height)? target = null;
        if (x is int px && y is int py)
        {
            foreach (var screen in list)
            {
                var sw = Math.Min(Math.Max(width, minWidth), screen.Width);
                var sh = Math.Min(Math.Max(height, minHeight), screen.Height);
                var visibleWidth = Math.Min(px + sw, screen.X + screen.Width) - Math.Max(px, screen.X);
                var visibleHeight = Math.Min(py + sh, screen.Y + screen.Height) - Math.Max(py, screen.Y);
                if (visibleWidth >= MinVisibleWidth && visibleHeight >= MinVisibleHeight)
                {
                    target = screen;
                    break;
                }
            }
        }

        var area = target ?? first;
        var w = Math.Min(Math.Max(width, minWidth), area.Width);
        var h = Math.Min(Math.Max(height, minHeight), area.Height);
        if (target is not null)
        {
            var clampedX = Math.Clamp(x!.Value, area.X, area.X + area.Width - w);
            var clampedY = Math.Clamp(y!.Value, area.Y, area.Y + area.Height - h);
            return (clampedX, clampedY, w, h);
        }

        return (first.X + (first.Width - w) / 2, first.Y + (first.Height - h) / 2, w, h);
    }

    public static double ClampOpacity(double value) =>
        double.IsNaN(value) ? DefaultOpacity : Math.Clamp(value, MinOpacity, 1.0);
}
