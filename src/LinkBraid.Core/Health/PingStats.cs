namespace LinkBraid.Core.Health;

/// <summary>Ping and loss over the latest probes. A lost probe is stored as null.</summary>
public sealed class PingStats
{
    private const int LossWindow = 60;
    private const int PingWindow = 5;

    private readonly Queue<double?> _probes = new();

    public double? PingMs => _probes.Where(p => p is not null).TakeLast(PingWindow).Select(p => p!.Value).ToList() is { Count: > 0 } recent
        ? Median(recent)
        : null;

    public double? LossPercent => _probes.Count == 0 ? null : 100.0 * _probes.Count(p => p is null) / _probes.Count;

    /// <summary>How many probes were lost since the line connected.</summary>
    public int Lost { get; private set; }

    public void Add(double? pingMs)
    {
        if (pingMs is null) Lost++;
        _probes.Enqueue(pingMs);
        if (_probes.Count > LossWindow) _probes.Dequeue();
    }

    public void Clear()
    {
        _probes.Clear();
        Lost = 0;
    }

    public static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
