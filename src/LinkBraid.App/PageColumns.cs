using System.Windows;
using System.Windows.Controls;

namespace LinkBraid.App;

/// <summary>
/// The parts of the page. A normal window shows them below each other, in their own order.
/// A wide or maximized one has room for two columns, so nothing is stretched and less has to be scrolled.
/// </summary>
public sealed class PageColumns : Panel
{
    private const double WideFrom = 1360, LeftShare = 0.55;
    private const double Gap = 16, Tallest = 720;
    private const double AboveThePage = 320; // the speeds, the braid and the hint

    /// <summary>In a wide window this part goes into the larger column on the left. The last one there grows, so both columns end level.</summary>
    public static readonly DependencyProperty IsLeftProperty = DependencyProperty.RegisterAttached("IsLeft", typeof(bool), typeof(PageColumns));

    /// <summary>The visible height of the window. The part that grows stays within it.</summary>
    public static readonly DependencyProperty VisibleHeightProperty = DependencyProperty.Register(
        nameof(VisibleHeight), typeof(double), typeof(PageColumns), new FrameworkPropertyMetadata(double.PositiveInfinity, FrameworkPropertyMetadataOptions.AffectsArrange));

    public double VisibleHeight { get => (double)GetValue(VisibleHeightProperty); set => SetValue(VisibleHeightProperty, value); }

    public static bool GetIsLeft(DependencyObject part) => (bool)part.GetValue(IsLeftProperty);

    public static void SetIsLeft(DependencyObject part, bool value) => part.SetValue(IsLeftProperty, value);

    private IEnumerable<UIElement> Shown => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed);

    protected override Size MeasureOverride(Size available)
    {
        var columns = Columns(available.Width);
        foreach (UIElement part in InternalChildren) part.Measure(new Size(columns.First(c => c.Has(part)).Width, double.PositiveInfinity));
        return new Size(double.IsInfinity(available.Width) ? 0 : available.Width, columns.Max(c => Shown.Where(c.Has).Sum(p => p.DesiredSize.Height + Gap) - Gap) is var height and > 0 ? height : 0);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var columns = Columns(final.Width);
        var grows = columns.Length > 1 ? Shown.Last(GetIsLeft) : null;
        var bottom = Math.Min(final.Height, Math.Min(Tallest, VisibleHeight - AboveThePage));
        foreach (var column in columns)
        {
            var top = 0.0;
            foreach (var part in Shown.Where(column.Has))
            {
                var height = part.DesiredSize.Height;
                if (part == grows) height = Math.Max(height, bottom - top);
                part.Arrange(new Rect(column.Left, top, column.Width, height));
                top += height + Gap;
            }
        }

        return final;
    }

    private (double Left, double Width, Func<UIElement, bool> Has)[] Columns(double width)
    {
        if (width < WideFrom || double.IsInfinity(width) || !Shown.Any(GetIsLeft)) return [(0, width, _ => true)];
        var left = Math.Round((width - Gap) * LeftShare);
        return [(0, left, GetIsLeft), (left + Gap, width - left - Gap, part => !GetIsLeft(part))];
    }
}
