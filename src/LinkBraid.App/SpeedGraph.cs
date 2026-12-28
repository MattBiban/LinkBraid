using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace LinkBraid.App;

/// <summary>
/// Draws the graph: one strand per series, the total as a filled shape in the text colour, and the newest numbers beside the line ends.
/// The mouse or the arrow keys show the exact numbers at any moment.
/// </summary>
public sealed class SpeedGraph : FrameworkElement
{
    private const double BottomGutter = 22, TopGutter = 26, WideEnoughForNames = 520, NameWidth = 110, LabelHeight = 18, LabelIndent = 18;
    private const double ShortestSpan = 10;

    public static readonly DependencyProperty SeriesProperty = Redraws<IReadOnlyList<GraphSeries>>(nameof(Series), []);
    public static readonly DependencyProperty MinutesProperty = Redraws(nameof(Minutes), 1);
    public static readonly DependencyProperty UnitProperty = Redraws(nameof(Unit), "Mbps");
    public static readonly DependencyProperty HighlightedProperty = Redraws<Guid?>(nameof(Highlighted), null);

    private Rect _plot;
    private double _span = ShortestSpan; // seconds from the left edge to now
    private double? _lookingAt; // seconds ago

    public IReadOnlyList<GraphSeries> Series { get => (IReadOnlyList<GraphSeries>)GetValue(SeriesProperty); set => SetValue(SeriesProperty, value); }
    public int Minutes { get => (int)GetValue(MinutesProperty); set => SetValue(MinutesProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public Guid? Highlighted { get => (Guid?)GetValue(HighlightedProperty); set => SetValue(HighlightedProperty, value); }

    private static DependencyProperty Redraws<T>(string name, T start) =>
        DependencyProperty.Register(name, typeof(T), typeof(SpeedGraph), new FrameworkPropertyMetadata(start, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var x = e.GetPosition(this).X;
        LookAt(x >= _plot.Left && x <= _plot.Right + 6 ? (_plot.Right - x) / _plot.Width * _span : null);
    }

    protected override void OnMouseLeave(MouseEventArgs e) => LookAt(null);

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => LookAt(null);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var step = Math.Max(1, _span / 60);
        double? wanted = e.Key switch
        {
            Key.Left => _lookingAt + step ?? 0,
            Key.Right => _lookingAt - step ?? 0,
            Key.Home => _span,
            Key.End => 0,
            Key.Escape when _lookingAt is not null => null,
            _ => double.NaN,
        };
        if (wanted is double.NaN) return;
        e.Handled = true;
        LookAt(wanted);
        if (wanted is { } seconds) UIElementAutomationPeer.FromElement(this)?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, Describe(seconds), nameof(SpeedGraph));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private void LookAt(double? secondsAgo)
    {
        _lookingAt = secondsAgo is { } seconds ? Math.Clamp(seconds, 0, _span) : null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext draw)
    {
        draw.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // so the mouse is noticed everywhere
        if (ActualWidth < 80 || ActualHeight < 60 || Series.Count == 0) return;

        var step = ScaleStep(Series.SelectMany(s => s.Points).Select(p => p.Value).Where(v => !double.IsNaN(v)).DefaultIfEmpty(0).Max(), out var steps);
        var top = step * steps;
        var scale = Enumerable.Range(0, steps + 1).Select(i => (Value: step * i, Text: Label((step * i).ToString("0.##", CultureInfo.InvariantCulture)))).ToList();
        var ends = Ends(ActualWidth >= WideEnoughForNames);
        var left = scale.Max(s => s.Text.Width) + 10;
        var right = ends.Select(e => LabelIndent + e.Number.Width + (e.Name?.Width + 6 ?? 0)).DefaultIfEmpty(0).Max() + 2;
        _span = Math.Clamp(Series.Max(s => s.Points[0].SecondsAgo), ShortestSpan, Minutes * 60); // shorter than chosen until there is enough to fill it
        _plot = new Rect(left, TopGutter, Math.Max(1, ActualWidth - left - right), ActualHeight - TopGutter - BottomGutter);

        DrawScale(draw, scale, top);
        DrawShade(draw, top);
        foreach (var series in Series) DrawSeries(draw, series, top);
        DrawEnds(draw, ends, top);
        if (_lookingAt is { } seconds) DrawNumbers(draw, top, seconds);
    }

    /// <summary>A round step that needs 3 to 5 of them to clear the highest value, so the lines use the height there is.</summary>
    public static double ScaleStep(double highest, out int steps)
    {
        highest = Math.Max(highest * 1.04, 0.8);
        var size = Math.Pow(10, Math.Floor(Math.Log10(highest)) - 1);
        var step = new[] { 2, 2.5, 5, 10, 20, 25 }.Select(s => s * size).First(s => highest / s <= 5);
        steps = Math.Max(3, (int)Math.Ceiling(highest / step));
        return step;
    }

    /// <summary>Moves labels apart until none overlap, each as close as possible to where it wants to be. Expects and keeps top to bottom order.</summary>
    public static double[] Spread(IReadOnlyList<double> wanted, double gap, double top, double bottom)
    {
        // Without the gaps, labels that would overlap form a group that shares its average place.
        var groups = new List<(double Sum, int Count)>();
        for (var i = 0; i < wanted.Count; i++)
        {
            groups.Add((wanted[i] - i * gap, 1));
            while (groups.Count > 1 && groups[^2].Sum / groups[^2].Count > groups[^1].Sum / groups[^1].Count)
            {
                groups[^2] = (groups[^2].Sum + groups[^1].Sum, groups[^2].Count + groups[^1].Count);
                groups.RemoveAt(groups.Count - 1);
            }
        }

        var lowest = Math.Max(top, bottom - (wanted.Count - 1) * gap);
        return [.. groups.SelectMany(g => Enumerable.Repeat(Math.Clamp(g.Sum / g.Count, top, lowest), g.Count)).Select((y, i) => y + i * gap)];
    }

    private void DrawScale(DrawingContext draw, List<(double Value, FormattedText Text)> scale, double top)
    {
        foreach (var (value, text) in scale)
        {
            var y = Math.Round(Y(value, top)) + 0.5;
            draw.DrawLine(new Pen(Theme(value == 0 ? "StrongEdge" : "Edge"), 1), new Point(_plot.Left, y), new Point(_plot.Right, y));
            draw.DrawText(text, new Point(_plot.Left - 10 - text.Width, y - text.Height / 2));
        }

        draw.DrawText(Label(Unit), new Point(0, 0));
        var end = Label("now");
        draw.DrawText(Label(Ago(_span)), new Point(_plot.Left, _plot.Bottom + 5));
        draw.DrawText(end, new Point(_plot.Right - end.Width, _plot.Bottom + 5));
    }

    /// <summary>Fills the space under the total, or under the only line there is.</summary>
    private void DrawShade(DrawingContext draw, double top)
    {
        if ((Series.FirstOrDefault(s => s.Line is null) ?? (Series.Count == 1 ? Series[0] : null)) is not { } series) return;
        draw.PushOpacity(series.Line is null ? 0.07 : 0.16);
        draw.DrawGeometry(Colour(series), null, Trace(series, top, closed: true));
        draw.Pop();
    }

    private void DrawSeries(DrawingContext draw, GraphSeries series, double top)
    {
        var isHighlighted = Highlighted == series.Line && series.Line is not null;
        var stroke = new Pen(Colour(series), isHighlighted ? 3.5 : 2.25) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (series.Dashed) stroke.DashStyle = new DashStyle([2, 2.4], 0);
        draw.PushOpacity(Highlighted is null || isHighlighted ? 1 : 0.22);
        draw.DrawGeometry(null, stroke, Trace(series, top, closed: false));
        draw.Pop();
    }

    /// <summary>A smooth line through every reading. It never rises above or dips below the readings themselves. NaN leaves a gap.</summary>
    private StreamGeometry Trace(GraphSeries series, double top, bool closed)
    {
        var line = new StreamGeometry();
        using (var pen = line.Open())
        {
            var run = new List<Point>();
            foreach (var point in series.Points)
            {
                if (double.IsNaN(point.Value)) Finish();
                else run.Add(new Point(X(point.SecondsAgo), Y(point.Value, top)));
            }

            Finish();

            void Finish()
            {
                if (run.Count > 0) DrawRun(pen, run, closed);
                run.Clear();
            }
        }

        line.Freeze();
        return line;
    }

    private void DrawRun(StreamGeometryContext pen, List<Point> run, bool closed)
    {
        pen.BeginFigure(closed ? new Point(run[0].X, _plot.Bottom) : run[0], closed, closed);
        if (closed) pen.LineTo(run[0], false, false);
        for (var i = 1; i < run.Count; i++)
        {
            var (from, to) = (run[i - 1], run[i]);
            var third = (to.X - from.X) / 3;
            pen.BezierTo(new Point(from.X + third, from.Y + Slope(run, i - 1) * third), new Point(to.X - third, to.Y - Slope(run, i) * third), to, !closed, true);
        }

        if (closed) pen.LineTo(new Point(run[^1].X, _plot.Bottom), false, false);
    }

    /// <summary>Flat at every peak and dip, otherwise the gentler side counts most. This is what stops the curve from overshooting.</summary>
    private static double Slope(List<Point> run, int i)
    {
        if (i == 0 || i == run.Count - 1) return 0;
        var before = (run[i].Y - run[i - 1].Y) / Math.Max(0.01, run[i].X - run[i - 1].X);
        var after = (run[i + 1].Y - run[i].Y) / Math.Max(0.01, run[i + 1].X - run[i].X);
        return before * after <= 0 ? 0 : 2 * before * after / (before + after);
    }

    private sealed record End(GraphSeries Series, double Value, FormattedText Number, FormattedText? Name);

    /// <summary>The newest numbers, one row per line and the total first, as many as fit. Download and upload of one line share a row.</summary>
    private List<End> Ends(bool withNames)
    {
        var room = Math.Max(1, (int)((ActualHeight - TopGutter - BottomGutter) / LabelHeight) + 1);
        return [.. Series.Where(HasEnd).GroupBy(s => s.Line).OrderBy(line => line.Key is not null).Take(room).Select(line =>
        {
            var (first, last) = (line.First(), line.Last());
            var number = first == last || !withNames ? Short(Newest(first)) : $"↓ {Short(Newest(first))}  ↑ {Short(Newest(last))}";
            var name = first == last ? first.Name : string.Concat(first.Name.Zip(last.Name).TakeWhile(c => c.First == c.Second).Select(c => c.First)).Trim();
            return new End(first, Newest(first), Number(number), withNames ? Label(name, "Ink", NameWidth) : null);
        })];
    }

    private static double Newest(GraphSeries series) => series.Points[^1].Value;

    private static bool HasEnd(GraphSeries series) => series.Points[^1] is { SecondsAgo: < 2, Value: not double.NaN };

    private void DrawEnds(DrawingContext draw, List<End> ends, double top)
    {
        var ordered = ends.OrderByDescending(e => e.Value).ToList();
        var places = Spread([.. ordered.Select(e => Y(e.Value, top))], LabelHeight, _plot.Top, _plot.Bottom);
        var numbers = ordered.Select(e => e.Number.Width).DefaultIfEmpty(0).Max();
        foreach (var series in Series.Where(HasEnd))
        {
            draw.PushOpacity(Highlighted is null || Highlighted == series.Line ? 1 : 0.35);
            draw.DrawEllipse(Colour(series), new Pen(Theme("Surface"), 2), new Point(_plot.Right, Y(Newest(series), top)), 5, 5);
            draw.Pop();
        }

        for (var i = 0; i < ordered.Count; i++)
        {
            var (end, at) = (ordered[i], new Point(_plot.Right, Y(ordered[i].Value, top)));
            var text = new Point(at.X + LabelIndent, places[i]);
            draw.PushOpacity(Highlighted is null || Highlighted == end.Series.Line ? 1 : 0.35);
            draw.DrawLine(new Pen(Colour(end.Series), 1), new Point(at.X + 6, at.Y), new Point(text.X - 4, text.Y));
            DrawRow(draw, end.Number, end.Name, text, numbers);
            draw.Pop();
        }
    }

    private void DrawNumbers(DrawingContext draw, double top, double wanted)
    {
        var rows = At(wanted);
        if (rows.Count == 0) return;

        var x = X(rows[0].Point.SecondsAgo);
        draw.DrawLine(new Pen(Theme("InkSoft"), 1), new Point(x, _plot.Top), new Point(x, _plot.Bottom));
        foreach (var (series, point) in rows) draw.DrawEllipse(Colour(series), new Pen(Theme("Surface"), 2), new Point(x, Y(point.Value, top)), 5, 5);

        var title = Label($"{Ago(rows[0].Point.SecondsAgo)}, {Unit}");
        var texts = rows.Select(r => (r.Series, Number: Number(Short(r.Point.Value)), Name: Label(r.Series.Name, "Ink", 180))).ToList();
        var numbers = texts.Max(t => t.Number.Width);
        var size = new Size(Math.Max(title.Width, 22 + numbers + 8 + texts.Max(t => t.Name.Width)) + 24, title.Height + 20 + texts.Count * LabelHeight);
        var left = x + 14 + size.Width > ActualWidth ? Math.Max(0, x - 14 - size.Width) : x + 14;
        var box = new Rect(new Point(left, Math.Max(0, Math.Min(_plot.Top, ActualHeight - size.Height))), size);
        draw.DrawRoundedRectangle(Theme("Surface"), new Pen(Theme("StrongEdge"), 1), box, 8, 8);
        draw.DrawText(title, new Point(box.Left + 12, box.Top + 8));
        var y = box.Top + 14 + title.Height + LabelHeight / 2;
        foreach (var (series, number, name) in texts)
        {
            var key = new Pen(Colour(series), 3);
            if (series.Dashed) key.DashStyle = new DashStyle([1.2, 1.2], 0);
            draw.DrawLine(key, new Point(box.Left + 12, y), new Point(box.Left + 26, y));
            DrawRow(draw, number, name, new Point(box.Left + 34, y), numbers);
            y += LabelHeight;
        }
    }

    /// <summary>A number and a name on one baseline, the numbers lined up on the right.</summary>
    private static void DrawRow(DrawingContext draw, FormattedText number, FormattedText? name, Point left, double numberWidth)
    {
        var baseline = left.Y + 4.5;
        draw.DrawText(number, new Point(left.X + numberWidth - number.Width, baseline - number.Baseline));
        if (name is not null) draw.DrawText(name, new Point(left.X + numberWidth + 7, baseline - name.Baseline));
    }

    /// <summary>What every series was at that moment, highest first.</summary>
    private List<(GraphSeries Series, GraphPoint Point)> At(double secondsAgo) =>
        [.. Series.Select(s => (Series: s, Point: s.Points.MinBy(p => Math.Abs(p.SecondsAgo - secondsAgo))))
            .Where(r => !double.IsNaN(r.Point.Value) && Math.Abs(r.Point.SecondsAgo - secondsAgo) < 3).OrderByDescending(r => r.Point.Value)];

    private string Describe(double secondsAgo)
    {
        var rows = At(secondsAgo);
        return rows.Count == 0 ? "Nothing to show yet" : $"{Ago(rows[0].Point.SecondsAgo)}: {string.Join(", ", rows.Select(r => $"{r.Series.Name} {Short(r.Point.Value)} {Unit}"))}";
    }

    private static string Ago(double seconds) => seconds switch
    {
        < 1 => "Now",
        < 59.5 => $"{seconds:0} seconds ago",
        < 90 => "1 minute ago",
        _ => string.Create(CultureInfo.InvariantCulture, $"{seconds / 60:0.#} minutes ago"),
    };

    private static string Short(double value) => value.ToString(value is >= 0.05 and < 9.95 ? "0.0" : "0", CultureInfo.InvariantCulture);

    private double X(double secondsAgo) => _plot.Right - secondsAgo / _span * _plot.Width;

    private double Y(double value, double top) => _plot.Bottom - value / top * _plot.Height;

    private Brush Colour(GraphSeries series) => series.Line is null ? Theme("Ink") : Palette.Brush(series.Colour);

    private Brush Theme(string name) => (Brush)FindResource(name);

    private FormattedText Label(string text, string brush = "InkSoft", double maxWidth = 0) =>
        Write(text, "TextFont", FontWeights.Normal, 12, brush, maxWidth);

    private FormattedText Number(string text) => Write(text, "NumberFont", FontWeights.SemiBold, 14, "Ink", 0);

    private FormattedText Write(string text, string font, FontWeight weight, double size, string brush, double maxWidth) => new(
        text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface((FontFamily)FindResource(font), FontStyles.Normal, weight, FontStretches.Normal),
        size, Theme(brush), VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = maxWidth, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    /// <summary>Lets a screen reader say what the graph shows now.</summary>
    private sealed class Peer(SpeedGraph graph) : FrameworkElementAutomationPeer(graph)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override string GetClassNameCore() => nameof(SpeedGraph);
        protected override string GetHelpTextCore() => $"{graph.Describe(0)}. Use the left and right arrow keys to look back.";
    }
}
