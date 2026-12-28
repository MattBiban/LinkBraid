using System.Collections.Concurrent;
using System.Net;
using LinkBraid.Core.Adapters;

namespace LinkBraid.Core.Health;

/// <param name="Alive">The line reached the internet.</param>
/// <param name="PingMs">Null when the ping target did not answer, which counts as a lost probe.</param>
public readonly record struct ProbeResult(bool Alive, double? PingMs);

public interface IPinger
{
    /// <summary>Returns the round trip in milliseconds, or null when nothing came back in time.</summary>
    Task<double?> PingAsync(Adapter from, IPAddress target, TimeSpan timeout, CancellationToken cancel);
}

public interface ILineProber
{
    Task<ProbeResult> ProbeAsync(Adapter adapter, CancellationToken cancel);
    void Forget(Guid adapter);
}

/// <summary>
/// Pings the target through one adapter. When the target is slow or silent it also asks a second address,
/// so an outage of the target itself never makes every line look dead.
/// </summary>
public sealed class LineProber(IPinger icmp, IPinger tcp) : ILineProber
{
    public static readonly IPAddress DefaultTarget = IPAddress.Parse("1.1.1.1");
    private static readonly IPAddress SecondTarget = IPAddress.Parse("8.8.8.8");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SecondOpinionAfter = TimeSpan.FromMilliseconds(400);
    private const int MissesToGiveUpOnTarget = 5;
    private const int TcpAnswersToSwitch = 3;

    private enum Method { Unknown, Icmp, Tcp }

    private sealed class Memory
    {
        public Method Method;
        public int TcpAnswers;
    }

    private readonly ConcurrentDictionary<Guid, Memory> _memory = new();
    private int _targetMisses;
    private bool _targetAnswered;

    public IPAddress Target
    {
        get;
        set
        {
            field = value;
            _targetMisses = 0;
            _targetAnswered = false;
            TargetIsSilent = false;
        }
    } = DefaultTarget;

    /// <summary>The chosen target never answered, so ping is measured to the default target instead.</summary>
    public bool TargetIsSilent { get; private set; }

    public IPAddress TargetInUse => TargetIsSilent ? DefaultTarget : Target;

    public void Forget(Guid adapter) => _memory.TryRemove(adapter, out _);

    public async Task<ProbeResult> ProbeAsync(Adapter adapter, CancellationToken cancel)
    {
        var memory = _memory.GetOrAdd(adapter.Id, _ => new Memory());
        var target = TargetInUse;
        var pinger = memory.Method == Method.Tcp ? tcp : icmp;

        var first = pinger.PingAsync(adapter, target, Timeout, cancel);
        await Task.WhenAny(first, Task.Delay(SecondOpinionAfter, cancel));
        if (first.IsCompletedSuccessfully && first.Result is { } quick) return Answered(quick);

        var second = pinger.PingAsync(adapter, target.Equals(DefaultTarget) ? SecondTarget : DefaultTarget, Timeout, cancel);
        var connect = memory.Method == Method.Unknown && !adapter.NeedsSignIn
            ? tcp.PingAsync(adapter, DefaultTarget, Timeout, cancel)
            : Task.FromResult<double?>(null);

        if (await first is { } slow) return Answered(slow);
        if (await second is not null)
        {
            if (memory.Method == Method.Unknown) memory.Method = Method.Icmp;
            CountMiss(target);
            return new(true, null);
        }

        if (await connect is not { } connectTime) return new(false, null);
        if (++memory.TcpAnswers >= TcpAnswersToSwitch) memory.Method = Method.Tcp;
        return new(true, connectTime);

        ProbeResult Answered(double ping)
        {
            if (memory.Method == Method.Unknown) memory.Method = Method.Icmp;
            if (target.Equals(Target)) _targetAnswered = true;
            return new(true, ping);
        }
    }

    private void CountMiss(IPAddress target)
    {
        if (_targetAnswered || target.Equals(DefaultTarget)) return;
        if (Interlocked.Increment(ref _targetMisses) >= MissesToGiveUpOnTarget) TargetIsSilent = true;
    }
}
