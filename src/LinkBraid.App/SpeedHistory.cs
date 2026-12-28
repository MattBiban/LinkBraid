using LinkBraid.Core;

namespace LinkBraid.App;

/// <param name="SecondsAgo">Counted back from the newest reading.</param>
/// <param name="Value">Mbps or milliseconds. NaN marks a gap.</param>
public readonly record struct GraphPoint(double SecondsAgo, double Value);

/// <param name="Line">Null for the total of all lines.</param>
/// <param name="Colour">Position in the palette. It belongs to the line and never changes. -1 is the total.</param>
public sealed record GraphSeries(string Name, Guid? Line, int Colour, bool Dashed, IReadOnlyList<GraphPoint> Points);

/// <summary>Remembers the last 15 minutes of every line, in memory only, and picks out what the graph should show.</summary>
public sealed class SpeedHistory
{
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(15);
    private const int TotalColour = -1;

    private readonly record struct Reading(Guid Line, double Down, double Up, double? Ping, bool CountsInTotal);

    private readonly Queue<(TimeSpan Time, Reading[] Lines)> _samples = new();
    private readonly List<(Guid Id, string Name)> _known = []; // the position is the colour
    private TimeSpan _now;

    /// <summary>Every line that has data to show, with its colour.</summary>
    public IEnumerable<(Guid Id, string Name, int Colour)> Lines =>
        _known.Select((line, colour) => (line.Id, line.Name, colour)).Where(l => _samples.Any(s => s.Lines.Any(r => r.Line == l.Id)));

    public void Add(TimeSpan now, IEnumerable<Line> lines)
    {
        _now = now;
        var online = lines.Where(l => l.IsOnline).ToList();
        foreach (var line in online)
        {
            var at = _known.FindIndex(k => k.Id == line.Id);
            if (at < 0) _known.Add((line.Id, line.Name));
            else _known[at] = (line.Id, line.Name);
        }

        _samples.Enqueue((now, [.. online.Select(l => new Reading(l.Id, l.DownBps / 1e6, l.UpBps / 1e6, l.PingMs, !l.Adapter.RunsOverAnotherLine))]));
        while (now - _samples.Peek().Time > Keep) _samples.Dequeue();
    }

    public IReadOnlyList<GraphSeries> Series(GraphChoices choices)
    {
        var visible = _samples.Where(s => _now - s.Time <= TimeSpan.FromMinutes(choices.Minutes)).ToList();
        var both = choices.Metric == GraphMetric.Both;
        var series = new List<GraphSeries>();

        foreach (var (id, name, colour) in Lines.Where(l => !choices.Hidden.Contains(l.Id)))
        {
            if (choices.Metric != GraphMetric.Upload) Add(both ? $"{name} down" : name, id, colour, false, choices.Metric == GraphMetric.Ping ? r => r.Ping : r => r.Down);
            if (choices.Metric is GraphMetric.Upload or GraphMetric.Both) Add(both ? $"{name} up" : name, id, colour, both, r => r.Up);
        }

        if (!choices.ShowTotal || choices.Metric == GraphMetric.Ping) return series;
        if (choices.Metric != GraphMetric.Upload) AddTotal(both ? "All lines down" : "All lines", false, r => r.Down);
        if (choices.Metric != GraphMetric.Download) AddTotal(both ? "All lines up" : "All lines", both, r => r.Up);
        return series;

        void Add(string name, Guid id, int colour, bool dashed, Func<Reading, double?> value) =>
            AddSeries(name, id, colour, dashed, readings => readings.Where(r => r.Line == id).Select(value).FirstOrDefault());

        void AddTotal(string name, bool dashed, Func<Reading, double> value) =>
            AddSeries(name, null, TotalColour, dashed, readings => readings.Any(r => r.CountsInTotal) ? readings.Where(r => r.CountsInTotal).Sum(value) : null);

        void AddSeries(string name, Guid? id, int colour, bool dashed, Func<Reading[], double?> value)
        {
            var points = new List<GraphPoint>();
            foreach (var (time, readings) in visible)
            {
                if (value(readings) is { } number) points.Add(new((_now - time).TotalSeconds, number));
                else if (points.Count > 0 && !double.IsNaN(points[^1].Value)) points.Add(new((_now - time).TotalSeconds, double.NaN));
            }

            if (points.Count > 0) series.Add(new(name, id, colour, dashed, points));
        }
    }

    /// <summary>The next 1, 2, 5, 10, 20, 50 and so on, for the top of the scale.</summary>
    public static double RoundUp(double highest)
    {
        if (highest <= 1) return 1;
        var size = Math.Pow(10, Math.Floor(Math.Log10(highest)));
        return new[] { 1, 2, 5, 10 }.Select(step => step * size).First(top => top >= highest);
    }
}
