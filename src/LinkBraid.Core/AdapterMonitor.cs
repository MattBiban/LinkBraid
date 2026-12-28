using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;

namespace LinkBraid.Core;

/// <summary>Watches every adapter: reads them once a second, probes the ones that can have internet, and reports the result.</summary>
public sealed class AdapterMonitor(IAdapterSource source, ILineProber prober, Func<AppSettings> settings)
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan TimerSlack = TimeSpan.FromMilliseconds(100);

    private sealed class Tracker
    {
        public readonly LineHealth Health = new();
        public readonly PingStats Stats = new();
        public readonly SpeedMeter Speed = new();
        public IPAddress? Address;
        public TimeSpan ProbedAt = TimeSpan.MinValue;
        public bool IsProbing;
        public int Session; // goes up on every connect and disconnect, so late answers can be recognised
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, Tracker> _trackers = [];
    private readonly CancellationTokenSource _stopping = new();
    private IReadOnlyList<Adapter> _adapters = [];
    private TimeSpan _speedReadAt = TimeSpan.MinValue;

    /// <summary>Raised on a background thread after every reading, and at once when a line goes up or down.</summary>
    public event Action<IReadOnlyList<Line>>? Updated;

    public IReadOnlyList<Line> Lines
    {
        get { lock (_lock) return Snapshot(); }
    }

    public async Task RunAsync(CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        using var wake = new SemaphoreSlim(0);
        void Wake(object? sender, EventArgs e) => wake.Release();
        NetworkChange.NetworkAddressChanged += Wake;
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                var started = clock.Elapsed;
                try
                {
                    Tick(started);
                }
                catch (Exception e)
                {
                    Trace.TraceError($"Reading the adapters failed: {e}");
                }

                var wait = ReadEvery - (clock.Elapsed - started);
                if (wait > TimeSpan.Zero) await wake.WaitAsync(wait, cancel);
                while (wake.CurrentCount > 0) await wake.WaitAsync(cancel);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            NetworkChange.NetworkAddressChanged -= Wake;
            await _stopping.CancelAsync();
        }
    }

    public void Tick(TimeSpan now)
    {
        var adapters = source.Read();
        List<Adapter> due;
        lock (_lock)
        {
            _adapters = adapters;
            foreach (var gone in _trackers.Where(t => adapters.All(a => a.Id != t.Key))) Disconnect(gone.Key, gone.Value);
            foreach (var adapter in adapters) FollowConnection(adapter);
            ReadSpeeds(now);
            due = [.. adapters.Where(a => IsDue(a, now))];
            foreach (var adapter in due)
            {
                var tracker = _trackers[adapter.Id];
                tracker.ProbedAt = now;
                tracker.IsProbing = true;
            }
        }

        foreach (var adapter in due) _ = ProbeAsync(adapter, _trackers[adapter.Id]);
        Updated?.Invoke(Lines);
    }

    private void FollowConnection(Adapter adapter)
    {
        if (!_trackers.TryGetValue(adapter.Id, out var tracker)) _trackers[adapter.Id] = tracker = new Tracker();
        var address = adapter.CanHaveInternet ? adapter.Address : null;
        if (Equals(tracker.Address, address)) return;

        Disconnect(adapter.Id, tracker);
        if (address is null) return;
        tracker.Address = address;
        tracker.ProbedAt = TimeSpan.MinValue;
        tracker.Health.Connected();
    }

    private void Disconnect(Guid id, Tracker tracker)
    {
        if (tracker.Address is null) return;
        tracker.Address = null;
        tracker.Session++;
        tracker.IsProbing = false;
        tracker.Health.Disconnected();
        tracker.Stats.Clear();
        prober.Forget(id);
    }

    private void ReadSpeeds(TimeSpan now)
    {
        // A network event can cause two readings close together, which would make the speed jump.
        if (_speedReadAt != TimeSpan.MinValue && now - _speedReadAt < ReadEvery - TimerSlack) return;
        _speedReadAt = now;
        foreach (var adapter in _adapters) _trackers[adapter.Id].Speed.Add(now, adapter.BytesReceived, adapter.BytesSent);
    }

    private bool IsDue(Adapter adapter, TimeSpan now)
    {
        var tracker = _trackers[adapter.Id];
        if (tracker.Address is null || tracker.IsProbing) return false;
        if (tracker.ProbedAt == TimeSpan.MinValue) return true;
        var interval = ProbeSchedule.Interval(settings().Ticked.Contains(adapter.Id), adapter.IsMetered, tracker.Health.IsUnsettled);
        return now - tracker.ProbedAt >= interval - TimerSlack;
    }

    private async Task ProbeAsync(Adapter adapter, Tracker tracker)
    {
        var session = tracker.Session;
        var result = default(ProbeResult);
        try
        {
            result = await prober.ProbeAsync(adapter, _stopping.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception e)
        {
            Trace.TraceError($"Probing {adapter.WindowsName} failed: {e}");
        }

        bool changed;
        lock (_lock)
        {
            if (session != tracker.Session) return;
            tracker.IsProbing = false;
            var before = (tracker.Health.State, tracker.Health.IsUsable);
            tracker.Health.Record(result.Alive);
            tracker.Stats.Add(result.PingMs);
            changed = before != (tracker.Health.State, tracker.Health.IsUsable);
        }

        if (changed) Updated?.Invoke(Lines);
    }

    private List<Line> Snapshot()
    {
        var current = settings();
        var names = AdapterNames.For(_adapters, current.Names);
        return [.. _adapters.Select(adapter =>
        {
            var tracker = _trackers[adapter.Id];
            return new Line
            {
                Adapter = adapter,
                Name = names[adapter.Id],
                State = tracker.Health.State,
                IsUsable = tracker.Health.IsUsable,
                IsTicked = current.Ticked.Contains(adapter.Id),
                PingMs = tracker.Stats.PingMs,
                LossPercent = tracker.Stats.LossPercent,
                LostProbes = tracker.Stats.Lost,
                DownBps = tracker.Speed.DownBps,
                UpBps = tracker.Speed.UpBps,
                CapacityBps = tracker.Speed.CapacityBps,
            };
        })];
    }
}
