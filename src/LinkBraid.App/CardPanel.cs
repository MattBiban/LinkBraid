using System.Windows;
using System.Windows.Controls;

namespace LinkBraid.App;

/// <summary>Lays out any number of cards in equal columns that fill the width, and wraps the rest onto new rows.</summary>
public sealed class CardPanel : Panel
{
    private const double MinCardWidth = 270;
    private const double MaxCardWidth = 676; // two of them fill the widest single column
    private const double Gap = 12;

    protected override Size MeasureOverride(Size available)
    {
        var (columns, cardWidth) = Columns(available.Width);
        foreach (UIElement child in InternalChildren) child.Measure(new Size(cardWidth, double.PositiveInfinity));
        var rows = RowHeights(columns);
        var width = double.IsInfinity(available.Width) ? columns * (cardWidth + Gap) - Gap : available.Width;
        return new Size(Math.Max(0, width), Math.Max(0, rows.Sum() + Gap * (rows.Count - 1)));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (columns, cardWidth) = Columns(final.Width);
        var rows = RowHeights(columns);
        var top = 0.0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var (row, column) = (i / columns, i % columns);
            if (row > 0 && column == 0) top += rows[row - 1] + Gap;
            InternalChildren[i].Arrange(new Rect(column * (cardWidth + Gap), top, cardWidth, rows[row]));
        }

        return final;
    }

    private (int Count, double Width) Columns(double available)
    {
        if (double.IsInfinity(available)) return (1, MaxCardWidth);
        var fitting = Math.Max(1, (int)((available + Gap) / (MinCardWidth + Gap)));
        var cards = Math.Max(1, InternalChildren.Count);
        var count = cards == fitting + 1 ? (cards + 1) / 2 : Math.Min(fitting, cards); // two even rows, rather than one card left over
        return (count, Math.Clamp((available - Gap * (count - 1)) / count, 0, MaxCardWidth));
    }

    private List<double> RowHeights(int columns) =>
        [.. InternalChildren.Cast<UIElement>().Chunk(columns).Select(row => row.Max(c => c.DesiredSize.Height))];
}
