using System.Net;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;

namespace LinkBraid.Core.MainConnection;

/// <summary>Finds the line with the steadiest ping before Gaming mode locks it.</summary>
public static class SteadyTest
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(180); // a little more than five a second
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    private const double AcceptableLossPercent = 1;

    public static async Task<Dictionary<Guid, IReadOnlyList<double?>>> RunAsync(IEnumerable<Adapter> adapters, IPinger pinger, IPAddress target, CancellationToken cancel)
    {
        var tests = adapters.Select(async adapter => (adapter.Id, Pings: await PingAsync(adapter))).ToList();
        return (await Task.WhenAll(tests)).ToDictionary(t => t.Id, t => t.Pings);

        async Task<IReadOnlyList<double?>> PingAsync(Adapter adapter)
        {
            var pings = new List<Task<double?>>();
            using var timer = new PeriodicTimer(Interval);
            for (var elapsed = TimeSpan.Zero; elapsed < Duration; elapsed += Interval)
            {
                pings.Add(pinger.PingAsync(adapter, target, Timeout, cancel));
                await timer.WaitForNextTickAsync(cancel);
            }

            return await Task.WhenAll(pings);
        }
    }

    /// <summary>The line with the lowest score. A line with more than 1% loss is out if another one loses less.</summary>
    public static Guid? Pick(IReadOnlyDictionary<Guid, IReadOnlyList<double?>> pings)
    {
        var answered = pings.Where(p => p.Value.Any(v => v is not null)).Select(p => (p.Key, Loss: Loss(p.Value), Score: Score(p.Value))).ToList();
        if (answered.Count == 0) return null;
        var leastLoss = answered.Min(a => a.Loss);
        return answered.Where(a => a.Loss <= AcceptableLossPercent || a.Loss <= leastLoss).MinBy(a => a.Score).Key;
    }

    /// <summary>Median ping plus twice the jitter, where jitter is the average change from one ping to the next.</summary>
    public static double Score(IReadOnlyList<double?> pings)
    {
        var values = pings.OfType<double>().ToList();
        var jitter = values.Count < 2 ? 0 : values.Zip(values.Skip(1), (a, b) => Math.Abs(a - b)).Average();
        return PingStats.Median(values) + 2 * jitter;
    }

    private static double Loss(IReadOnlyList<double?> pings) => 100.0 * pings.Count(p => p is null) / pings.Count;
}
