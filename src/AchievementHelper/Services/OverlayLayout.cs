namespace AchievementHelper.Services;

/// <summary>
/// Keeps the overlay window on a screen the user can see, whatever monitors were connected when it was saved.
/// </summary>
public static class OverlayLayout
{
    public const int MinWidth = 240;
    public const int MinHeight = 120;
    public const double MinOpacity = 0.3;
    public const double DefaultOpacity = 0.85;

    private const int MinVisibleWidth = 80;
    private const int MinVisibleHeight = 40;

    public static (int X, int Y, int Width, int Height) Clamp(
        int? x, int? y, int width, int height, IReadOnlyList<(int X, int Y, int Width, int Height)> screens)
    {
        var list = screens.Count > 0 ? screens : [(0, 0, 1920, 1080)];
        var first = list[0];

        (int X, int Y, int Width, int Height)? target = null;
        if (x is int px && y is int py)
        {
            foreach (var screen in list)
            {
                var visibleWidth = Math.Min(px + width, screen.X + screen.Width) - Math.Max(px, screen.X);
                var visibleHeight = Math.Min(py + height, screen.Y + screen.Height) - Math.Max(py, screen.Y);
                if (visibleWidth >= MinVisibleWidth && visibleHeight >= MinVisibleHeight)
                {
                    target = screen;
                    break;
                }
            }
        }

        var area = target ?? first;
        var w = Math.Min(Math.Max(width, MinWidth), area.Width);
        var h = Math.Min(Math.Max(height, MinHeight), area.Height);
        if (target is not null)
            return (x!.Value, y!.Value, w, h);

        return (first.X + (first.Width - w) / 2, first.Y + (first.Height - h) / 2, w, h);
    }

    public static double ClampOpacity(double value) =>
        double.IsNaN(value) ? DefaultOpacity : Math.Clamp(value, MinOpacity, 1.0);
}
