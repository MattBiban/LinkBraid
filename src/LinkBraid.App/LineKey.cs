using System.Windows;
using System.Windows.Media;

namespace LinkBraid.App;

/// <summary>The short bar in a line's colour, as in the graph. Redraws when the theme changes, because the colours have a light and a dark step.</summary>
public sealed class LineKey : FrameworkElement
{
    public static readonly DependencyProperty ColourProperty = DependencyProperty.Register(
        nameof(Colour), typeof(int?), typeof(LineKey), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty ThemeBrushProperty = DependencyProperty.Register(
        "ThemeBrush", typeof(Brush), typeof(LineKey), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public LineKey() => SetResourceReference(ThemeBrushProperty, "Ink");

    /// <summary>Position in the palette.</summary>
    public int? Colour { get => (int?)GetValue(ColourProperty); set => SetValue(ColourProperty, value); }

    protected override void OnRender(DrawingContext draw) =>
        draw.DrawRoundedRectangle(Palette.Brush(Colour ?? -1), null, new Rect(RenderSize), ActualHeight / 2, ActualHeight / 2);
}
