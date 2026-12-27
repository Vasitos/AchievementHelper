using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace AchievementHelper.Controls;

/// <summary>
/// Draws one of the line icons in <c>Themes/Icons.axaml</c> with the current text color.
/// Set <c>ctrl:Icon.Data</c> on a button to show the icon before its text.
/// </summary>
public sealed class Icon : TemplatedControl
{
    public static readonly AttachedProperty<Geometry?> DataProperty =
        AvaloniaProperty.RegisterAttached<Icon, TemplatedControl, Geometry?>("Data");

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public static Geometry? GetData(TemplatedControl control) => control.GetValue(DataProperty);
    public static void SetData(TemplatedControl control, Geometry? value) => control.SetValue(DataProperty, value);
}
