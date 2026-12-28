using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace LinkBraid.App;

/// <summary>Puts one tag on each strand of the braid behind it.</summary>
public sealed class BraidTags : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement tag in InternalChildren) tag.Measure(new Size(180, double.PositiveInfinity));
        return new Size(InternalChildren.Cast<UIElement>().Select(t => t.DesiredSize.Width).DefaultIfEmpty(0).Max(), 0);
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var size = InternalChildren[i].DesiredSize;
            InternalChildren[i].Arrange(new Rect(new Point(0, final.Height / 2 + Braid.Lane(i, InternalChildren.Count) - size.Height / 2), size));
        }

        return final;
    }
}

/// <summary>
/// The picture behind the Combine button. Every connection is a strand, thicker when it carries more.
/// With Combine on, the ticked strands run into the button and leave it as one braid. The others pass it by.
/// </summary>
public sealed class Braid : FrameworkElement
{
    /// <summary>The page is never wider than this.</summary>
    public const double MaxPageWidth = 1240;

    private const double PageMargin = 28, Halo = 5, NoteHeight = 24;
    private const double ThinnestStrand = 2, ThickestStrand = 15, FastLineBps = 50e6;
    private const double DriftPerSecond = 16;

    /// <summary>The slow drift needs few pictures a second. Only strands that change places get more.</summary>
    private static readonly TimeSpan Slow = TimeSpan.FromMilliseconds(66), Quick = TimeSpan.FromMilliseconds(40);

    public static readonly DependencyProperty LinesProperty = DependencyProperty.Register(
        nameof(Lines), typeof(IEnumerable<LineCardViewModel>), typeof(Braid), new PropertyMetadata(null, (braid, e) => ((Braid)braid).Watch(e)));
    public static readonly DependencyProperty IsCombiningProperty = Refreshes(nameof(IsCombining), false);
    public static readonly DependencyProperty IsGamingProperty = Refreshes(nameof(IsGaming), false);
    public static readonly DependencyProperty HighlightedProperty = Refreshes<Guid?>(nameof(Highlighted), null);
    public static readonly DependencyProperty TagsWidthProperty = Refreshes(nameof(TagsWidth), 0.0);
    public static readonly DependencyProperty ButtonWidthProperty = Refreshes(nameof(ButtonWidth), 0.0);
    public static readonly DependencyProperty ButtonHeightProperty = Refreshes(nameof(ButtonHeight), 0.0);

    private static readonly DependencyProperty ThemeBrushProperty = Refreshes<Brush?>("ThemeBrush", null); // redraws when the theme changes

    private readonly List<Strand> _strands = [];
    private readonly List<LineCardViewModel> _watched = [];
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Render);
    private readonly Stopwatch _sinceTick = new();
    private Window? _window;
    private double _drift;

    public Braid()
    {
        SetResourceReference(ThemeBrushProperty, "Ground");
        _clock.Tick += (_, _) => Tick();
        Loaded += (_, _) => WatchWindow(Window.GetWindow(this));
        Unloaded += (_, _) => WatchWindow(null);
        IsVisibleChanged += (_, _) => Refresh();
        SizeChanged += (_, _) => Refresh();
    }

    public IEnumerable<LineCardViewModel>? Lines { get => (IEnumerable<LineCardViewModel>?)GetValue(LinesProperty); set => SetValue(LinesProperty, value); }
    public bool IsCombining { get => (bool)GetValue(IsCombiningProperty); set => SetValue(IsCombiningProperty, value); }
    public bool IsGaming { get => (bool)GetValue(IsGamingProperty); set => SetValue(IsGamingProperty, value); }
    public Guid? Highlighted { get => (Guid?)GetValue(HighlightedProperty); set => SetValue(HighlightedProperty, value); }
    /// <summary>Room for the tags on the left, where the strands stay straight. 0 when there are none.</summary>
    public double TagsWidth { get => (double)GetValue(TagsWidthProperty); set => SetValue(TagsWidthProperty, value); }
    public double ButtonWidth { get => (double)GetValue(ButtonWidthProperty); set => SetValue(ButtonWidthProperty, value); }
    public double ButtonHeight { get => (double)GetValue(ButtonHeightProperty); set => SetValue(ButtonHeightProperty, value); }

    /// <summary>Someone may be looking, and Windows' "Animation effects" is on. A game in front of the app stops all movement.</summary>
    private bool CanMove => SystemParameters.ClientAreaAnimation && IsVisible && _window is { IsActive: true, WindowState: not WindowState.Minimized };

    private static DependencyProperty Refreshes<T>(string name, T start) =>
        DependencyProperty.Register(name, typeof(T), typeof(Braid), new PropertyMetadata(start, (braid, _) => ((Braid)braid).Refresh()));

    protected override Size MeasureOverride(Size available)
    {
        var height = Math.Max(148, 2 * Lane(_strands.Count - 1, _strands.Count) + 44);
        return new Size(double.IsInfinity(available.Width) ? 0 : available.Width, height);
    }

    private void Watch(DependencyPropertyChangedEventArgs change)
    {
        if (change.OldValue is INotifyCollectionChanged old) old.CollectionChanged -= LinesChanged;
        if (change.NewValue is INotifyCollectionChanged lines) lines.CollectionChanged += LinesChanged;
        LinesChanged(null, null);
    }

    private void LinesChanged(object? sender, NotifyCollectionChangedEventArgs? e)
    {
        foreach (var line in _watched) line.PropertyChanged -= LineChanged;
        _watched.Clear();
        _watched.AddRange(Lines ?? []);
        foreach (var line in _watched) line.PropertyChanged += LineChanged;
        Refresh();
    }

    private void LineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LineCardViewModel.Line) or nameof(LineCardViewModel.Colour) or nameof(LineCardViewModel.IsMain)) Refresh();
    }

    private void WatchWindow(Window? window)
    {
        if (_window is not null)
        {
            _window.Activated -= WindowChanged;
            _window.Deactivated -= WindowChanged;
            _window.StateChanged -= WindowChanged;
        }

        _window = window;
        if (window is not null)
        {
            window.Activated += WindowChanged;
            window.Deactivated += WindowChanged;
            window.StateChanged += WindowChanged;
        }

        Refresh();
    }

    private void WindowChanged(object? sender, EventArgs e) => Refresh();

    /// <summary>Works out where every strand belongs, then moves it there: gently when movement is allowed, at once when not.</summary>
    private void Refresh()
    {
        var count = _strands.Count;
        _strands.RemoveAll(s => _watched.All(line => line.Id != s.Id));
        foreach (var line in _watched.Where(line => _strands.All(s => s.Id != line.Id))) _strands.Add(new Strand { Id = line.Id, IsNew = true });
        _strands.Sort((a, b) => _watched.FindIndex(l => l.Id == a.Id) - _watched.FindIndex(l => l.Id == b.Id));
        if (_strands.Count != count) InvalidateMeasure();

        SetGoals();
        foreach (var strand in _strands.Where(s => s.IsNew || !CanMove)) strand.Settle();
        foreach (var strand in _strands) strand.IsNew = ActualHeight == 0; // not on screen yet, so nothing to move from

        var isMoving = CanMove && (_strands.Any(s => !s.IsSettled) || _strands.Count(s => s.IsJoined) > 1);
        if (isMoving && !_clock.IsEnabled) _sinceTick.Restart();
        var pace = _strands.All(s => s.IsInPlace) ? Slow : Quick;
        if (_clock.Interval != pace) _clock.Interval = pace;
        _clock.IsEnabled = isMoving;
        InvalidateVisual();
    }

    private void SetGoals()
    {
        var middle = ActualHeight / 2;
        var fastest = _watched.Select(Speed).DefaultIfEmpty(0).Max();
        for (var i = 0; i < _strands.Count; i++)
        {
            var (strand, line) = (_strands[i], _watched[i]);
            strand.Colour = line.Colour ?? -1;
            strand.IsMain = line.IsMain;
            strand.IsJoined = IsCombining && line.IsMerged && line.Line.IsUsable;
            strand.Width.Goal = ThinnestStrand + (ThickestStrand - ThinnestStrand) * Math.Sqrt(Speed(line) / Math.Max(FastLineBps, fastest));
            strand.Entry.Goal = middle;
            strand.Left.Goal = strand.Right.Goal = middle + Lane(i, _strands.Count);
        }

        // Gaming mode keeps the main line clear for as long as another line can carry the rest.
        if (IsGaming && _strands.Count(s => s.IsJoined) > 1 && _strands.Find(s => s.IsMain) is { } main) main.IsJoined = false;

        var joined = _strands.Where(s => s.IsJoined).ToList();
        for (var i = 0; i < joined.Count; i++)
        {
            joined[i].Entry.Goal = middle + (i - (joined.Count - 1) / 2.0) * Math.Min(14, 36.0 / joined.Count);
            joined[i].Turn = 2 * Math.PI * i / joined.Count;
        }

        foreach (var strand in _strands) strand.Bond.Goal = strand.IsJoined ? 1 : 0;
        if (!IsCombining) return;

        var above = _strands.Where((s, i) => !s.IsJoined && i * 2 < _strands.Count).ToList();
        var below = _strands.Where((s, i) => !s.IsJoined && i * 2 >= _strands.Count).ToList();
        var nearest = ButtonHeight / 2 + 16;
        for (var i = 0; i < above.Count; i++) above[i].Right.Goal = middle - nearest - Step(above.Count) * (above.Count - 1 - i);
        for (var i = 0; i < below.Count; i++) below[i].Right.Goal = middle + nearest + Step(below.Count) * i;

        double Step(int strands) => Math.Clamp((middle - nearest - 10) / Math.Max(1, strands - 1), 0, 20);
        static double Speed(LineCardViewModel line) => line.Line.DownBps + line.Line.UpBps;
    }

    /// <summary>How far a strand on its own runs from the middle. It passes behind the button or well clear of it, never half hidden.</summary>
    internal static double Lane(int i, int count)
    {
        var fromMiddle = i - (count - 1) / 2.0;
        var steps = Math.Floor(Math.Abs(fromMiddle));
        return steps == 0 ? fromMiddle * (count == 2 ? 44 : 30) : Math.Sign(fromMiddle) * (44 + 28 * (steps - 1));
    }

    private void Tick()
    {
        var seconds = Math.Min(0.1, _sinceTick.Elapsed.TotalSeconds);
        _sinceTick.Restart();
        _drift += DriftPerSecond * seconds;
        foreach (var strand in _strands) strand.Move(1 - Math.Exp(-seconds * 6));
        Refresh();
    }

    protected override void OnRender(DrawingContext draw)
    {
        var button = new Rect((ActualWidth - ButtonWidth) / 2, (ActualHeight - ButtonHeight) / 2, ButtonWidth, ButtonHeight);
        if (ActualWidth <= ButtonWidth || button.Width == 0) return;
        draw.PushClip(new RectangleGeometry(new Rect(RenderSize)));

        if (_strands.Count == 0) DrawLooseEnds(draw, button);
        var side = Math.Max(PageMargin, (ActualWidth - MaxPageWidth) / 2);
        var bend = TagsWidth == 0 ? 0 : Math.Max(0, Math.Min(button.Left - 60, side + TagsWidth + 12));

        var joined = _strands.Where(s => s.IsJoined).ToList();
        var weave = new Weave(joined.Count, joined.Sum(s => s.Width.Now), button, _drift);
        var ground = Theme("Ground");
        var paths = _strands.Select(s => (Strand: s, Path: Trace(s, weave, button, bend))).ToList();
        foreach (var (strand, path) in paths) Stroke(path.Under, strand, PenLineCap.Flat);
        foreach (var (strand, path) in paths) Stroke(path.Over, strand, PenLineCap.Round); // round, to hide the seam with the part below

        if (TagsWidth > 0 && IsCombining && IsGaming && _strands.Find(s => s.IsMain && !s.IsJoined) is { } clear) DrawNote(draw, "Kept clear for games", clear.Right.Now, ActualWidth - side);
        draw.Pop();

        void Stroke(Geometry path, Strand strand, PenLineCap ends)
        {
            var colour = Palette.Brush(strand.Colour);
            if (Highlighted is { } line && line != strand.Id) colour = Fade(colour, ground);
            draw.DrawGeometry(null, new Pen(ground, strand.Width.Now + Halo) { LineJoin = PenLineJoin.Round }, path);
            draw.DrawGeometry(null, new Pen(colour, strand.Width.Now) { LineJoin = PenLineJoin.Round, StartLineCap = ends, EndLineCap = ends }, path);
        }
    }

    /// <summary>One strand from the left edge to the right edge, split into the parts that pass under the others and the parts that pass over.</summary>
    private (Geometry Under, Geometry Over) Trace(Strand strand, Weave weave, Rect button, double bend)
    {
        var (under, over) = (new StreamGeometry(), new StreamGeometry());
        using (var underPen = under.Open())
        using (var overPen = over.Open())
        {
            var at = new Point(-10, strand.Left.Now);
            var wasOver = false;
            underPen.BeginFigure(at, false, false);
            for (var x = Math.Max(0, bend); x < ActualWidth + 10; x += 5)
            {
                var isOver = x > button.Right && strand.Bond.Now > 0.4 && weave.IsOver(x, strand.Turn);
                var pen = isOver ? overPen : underPen;
                if (isOver != wasOver) pen.BeginFigure(at, false, false);
                at = new Point(x, Y(x));
                pen.LineTo(at, true, true);
                wasOver = isOver;
            }
        }

        under.Freeze();
        over.Freeze();
        return (under, over);

        double Y(double x)
        {
            var apart = Between(strand.Left.Now, strand.Right.Now, Smooth((x - bend) / (button.Left - bend)));
            if (strand.Bond.Now < 0.001) return apart;
            var together = x < button.Left
                ? Between(strand.Left.Now, strand.Entry.Now, Smooth((x - bend) / (button.Left - bend)))
                : Between(strand.Entry.Now, weave.Y(x, strand.Turn), Smooth((x - button.Left) / button.Width));
            return Between(apart, together, strand.Bond.Now);
        }
    }

    /// <summary>No connection at all: two loose ends that do not reach the button.</summary>
    private void DrawLooseEnds(DrawingContext draw, Rect button)
    {
        var pen = new Pen(Theme("StrongEdge"), 2) { DashStyle = new DashStyle([1, 4], 0), DashCap = PenLineCap.Round };
        foreach (var y in new[] { ActualHeight / 2 - 9, ActualHeight / 2 + 9 })
        {
            draw.DrawLine(pen, new Point(0, y), new Point(button.Left - 36, y));
            draw.DrawLine(pen, new Point(button.Right + 36, y), new Point(ActualWidth, y));
        }
    }

    private void DrawNote(DrawingContext draw, string words, double middle, double right)
    {
        var text = new FormattedText(words, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface((FontFamily)FindResource("TextFont"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            12, Theme("Ink"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var box = new Rect(right - text.Width - 20, Math.Round(middle - NoteHeight / 2), text.Width + 20, NoteHeight);
        draw.DrawRoundedRectangle(Theme("Surface"), new Pen(Theme("StrongEdge"), 1), box, 7, 7);
        draw.DrawText(text, new Point(box.Left + 10, box.Top + (box.Height - text.Height) / 2));
    }

    private SolidColorBrush Theme(string name) => (SolidColorBrush)FindResource(name);

    /// <summary>Mixed into the background instead of see-through, so a strand below never shines through.</summary>
    private static SolidColorBrush Fade(SolidColorBrush colour, SolidColorBrush ground) => new(ground.Color + (colour.Color - ground.Color) * 0.25f);

    private static double Between(double from, double to, double share) => from + (to - from) * share;

    private static double Smooth(double share)
    {
        share = Math.Clamp(share, 0, 1);
        return share * share * (3 - 2 * share);
    }

    /// <summary>A flat plait of any number of strands. Every strand follows the same wave, one step behind the previous one.</summary>
    private readonly struct Weave
    {
        private readonly double _height, _length, _start, _middle;
        private readonly int _turnsOver;

        public Weave(int strands, double totalWidth, Rect button, double drift)
        {
            _height = strands < 2 ? 0 : Math.Clamp((totalWidth + strands * 3) * 0.4, 8, button.Height / 2 - 7);
            _length = Math.Max(90, _height * 2 * Math.PI / 0.8);
            _start = button.Right + drift;
            _middle = button.Top + button.Height / 2;

            // Two strands meet where their waves cross. Sharing no divisor with their number means one is always clearly on top there.
            _turnsOver = strands == 2 ? 3 : 2;
            while (strands > 1 && Divisor(strands, _turnsOver) != 1) _turnsOver++;
        }

        public double Y(double x, double turn) => _middle + _height * Math.Cos(Angle(x, turn));

        public bool IsOver(double x, double turn) => _height > 0 && Math.Sin(_turnsOver * Angle(x, turn)) > 0;

        private double Angle(double x, double turn) => 2 * Math.PI * (x - _start) / _length + turn;

        private static int Divisor(int a, int b) => b == 0 ? Math.Max(1, a) : Divisor(b, a % b);
    }

    /// <summary>A number on its way to where it should be.</summary>
    private struct Eased
    {
        public double Now, Goal;

        public readonly bool IsSettled => Now == Goal;

        public void Move(double share) => Now = Math.Abs(Goal - Now) < 0.02 ? Goal : Now + (Goal - Now) * share;
    }

    private sealed class Strand
    {
        public required Guid Id;
        public int Colour;
        public bool IsMain, IsJoined, IsNew;
        public double Turn;

        /// <summary>Left and Right are its heights on either side when it is on its own, Entry is where it meets the button, Bond is 0 when apart and 1 when braided.</summary>
        public Eased Width, Left, Right, Entry, Bond;

        public bool IsInPlace => Left.IsSettled && Right.IsSettled && Entry.IsSettled && Bond.IsSettled;
        public bool IsSettled => IsInPlace && Width.IsSettled;

        public void Settle() => Move(1);

        public void Move(double share)
        {
            Width.Move(share);
            Left.Move(share);
            Right.Move(share);
            Entry.Move(share);
            Bond.Move(share);
        }
    }
}
