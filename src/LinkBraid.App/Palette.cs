using System.Windows;
using System.Windows.Media;

namespace LinkBraid.App;

/// <summary>One colour per adapter, in a fixed order that stays apart for colour-blind readers, with separate steps for light and dark.</summary>
public static class Palette
{
    private static readonly SolidColorBrush[] Light = Brushes("#257de0", "#f47230", "#00b894", "#f2a600", "#ee7fac", "#008a17", "#6a4ce2", "#ec4647");
    private static readonly SolidColorBrush[] Dark = Brushes("#338ced", "#e76624", "#00a888", "#d28e05", "#e24d8b", "#0aac23", "#9887ef", "#eb6263");

    /// <summary>Read from Windows' own theme, which switches by itself.</summary>
    internal static bool IsDark => Application.Current?.TryFindResource("TextFillColorPrimaryBrush") is SolidColorBrush { Color: var text } && text.R > 128;

    public static SolidColorBrush Brush(int colour)
    {
        var set = IsDark ? Dark : Light;
        return colour >= 0 && colour < set.Length ? set[colour] : System.Windows.Media.Brushes.Gray;
    }

    private static SolidColorBrush[] Brushes(params string[] colours) => [.. colours.Select(c =>
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c));
        brush.Freeze();
        return brush;
    })];
}
