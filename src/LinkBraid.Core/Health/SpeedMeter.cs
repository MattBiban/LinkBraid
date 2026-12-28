namespace LinkBraid.Core.Health;

/// <summary>Turns the byte counters of an adapter into current speed and an estimate of what the line can carry.</summary>
public sealed class SpeedMeter
{
    private static readonly TimeSpan CapacityWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Memory = TimeSpan.FromMinutes(10);

    private readonly Queue<(TimeSpan Time, ulong Total)> _recent = new();
    private readonly LinkedList<(TimeSpan Time, double Bps)> _best = new(); // highest first, newer entries behind
    private (TimeSpan Time, ulong Received, ulong Sent)? _last;

    public double DownBps { get; private set; }
    public double UpBps { get; private set; }

    /// <summary>Best five-second average of the last ten minutes, both directions together. Zero until there is data.</summary>
    public double CapacityBps => _best.First?.Value.Bps ?? 0;

    public void Add(TimeSpan now, ulong received, ulong sent)
    {
        if (_last is not { } last || received < last.Received || sent < last.Sent)
        {
            DownBps = UpBps = 0;
            _recent.Clear();
        }
        else if (now > last.Time)
        {
            var seconds = (now - last.Time).TotalSeconds;
            DownBps = (received - last.Received) * 8 / seconds;
            UpBps = (sent - last.Sent) * 8 / seconds;
        }

        _last = (now, received, sent);
        UpdateCapacity(now, received + sent);
    }

    private void UpdateCapacity(TimeSpan now, ulong total)
    {
        _recent.Enqueue((now, total));
        while (_recent.Count > 1 && now - _recent.ElementAt(1).Time >= CapacityWindow) _recent.Dequeue();
        while (_best.First is { } first && now - first.Value.Time > Memory) _best.RemoveFirst();

        var (start, startTotal) = _recent.Peek();
        if (now - start < CapacityWindow) return;
        var average = (total - startTotal) * 8 / (now - start).TotalSeconds;
        while (_best.Last is { } newest && newest.Value.Bps <= average) _best.RemoveLast();
        _best.AddLast((now, average));
    }
}
