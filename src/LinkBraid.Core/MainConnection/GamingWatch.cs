namespace LinkBraid.Core.MainConnection;

/// <summary>Watches the main line while Gaming mode is on.</summary>
/// <param name="normalPingMs">The usual ping of the line when Gaming mode started.</param>
public sealed class GamingWatch(double normalPingMs)
{
    private const double TooHighMs = 30;
    private static readonly TimeSpan HighFor = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ShowLossFor = TimeSpan.FromSeconds(15);

    private TimeSpan? _highSince;
    private TimeSpan? _lostAt;
    private int? _lost;

    /// <param name="lost">How many probes were lost in total so far.</param>
    /// <returns>A warning, or null while all is well.</returns>
    public string? Update(TimeSpan now, string line, double? pingMs, int lost)
    {
        if (lost > _lost) _lostAt = now;
        _lost = lost;

        if (pingMs - normalPingMs >= TooHighMs) _highSince ??= now;
        else _highSince = null;

        if (_highSince is { } since && now - since >= HighFor) return $"{line}'s ping is {pingMs:0} ms, normally {normalPingMs:0} ms.";
        return _lostAt is { } at && now - at < ShowLossFor ? $"{line} is losing packets. Your game may stutter." : null;
    }
}
