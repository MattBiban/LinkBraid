using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using LinkBraid.Core;

namespace LinkBraid.App;

/// <summary>The graph and the choices above it. Every choice is saved.</summary>
public sealed partial class GraphViewModel(SettingsStore settings) : ObservableObject
{
    private static readonly TimeSpan SampleEvery = TimeSpan.FromMilliseconds(900);

    private readonly SpeedHistory _history = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan? _sampledAt;

    public ObservableCollection<GraphLineViewModel> Lines { get; } = [];

    public IReadOnlyList<GraphSeries> Series => _history.Series(Choices);
    public string Unit => Metric == GraphMetric.Ping ? "ms" : "Mbps";
    public bool CanShowTotal => Metric != GraphMetric.Ping;

    /// <summary>The line whose card the mouse is on.</summary>
    [ObservableProperty] public partial Guid? Highlighted { get; set; }

    public GraphMetric Metric
    {
        get => Choices.Metric;
        set => Choose(c => c with { Metric = value });
    }

    public int Minutes
    {
        get => Choices.Minutes;
        set => Choose(c => c with { Minutes = value });
    }

    public bool ShowTotal
    {
        get => Choices.ShowTotal;
        set => Choose(c => c with { ShowTotal = value });
    }

    private GraphChoices Choices => settings.Current.Graph;

    internal bool IsShown(Guid line) => !Choices.Hidden.Contains(line);

    internal void Show(Guid line, bool shown) => Choose(c => c with { Hidden = shown ? c.Hidden.Remove(line) : c.Hidden.Add(line) });

    internal void Add(IReadOnlyList<Line> lines)
    {
        if (_clock.Elapsed - _sampledAt < SampleEvery) return;
        _sampledAt = _clock.Elapsed;
        _history.Add(_clock.Elapsed, lines);

        var known = _history.Lines.ToList();
        foreach (var gone in Lines.Where(l => known.All(k => k.Id != l.Id)).ToList()) Lines.Remove(gone);
        foreach (var (id, name, colour) in known)
        {
            if (Lines.FirstOrDefault(l => l.Id == id) is { } line) line.Name = name;
            else Lines.Add(new GraphLineViewModel(this, id, colour) { Name = name });
        }

        OnPropertyChanged(nameof(Series));
    }

    /// <summary>The colour belongs to the line, so its card uses the same one.</summary>
    internal int? ColourOf(Guid line) => Lines.FirstOrDefault(l => l.Id == line)?.Colour;

    private void Choose(Func<GraphChoices, GraphChoices> change)
    {
        settings.Update(s => s with { Graph = change(s.Graph) });
        OnPropertyChanged(string.Empty);
    }
}

public sealed partial class GraphLineViewModel(GraphViewModel graph, Guid id, int colour) : ObservableObject
{
    /// <summary>What a screen reader says for this item.</summary>
    public override string ToString() => Name;

    public Guid Id => id;
    public int Colour => colour;

    [ObservableProperty] public partial string Name { get; set; } = "";

    public bool IsShown
    {
        get => graph.IsShown(id);
        set
        {
            graph.Show(id, value);
            OnPropertyChanged();
        }
    }
}
