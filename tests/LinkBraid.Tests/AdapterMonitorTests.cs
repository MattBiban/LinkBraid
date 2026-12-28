using LinkBraid.Core;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;

namespace LinkBraid.Tests;

public class AdapterMonitorTests
{
    private sealed class FakeSource : IAdapterSource
    {
        public List<Adapter> Adapters { get; } = [];
        public IReadOnlyList<Adapter> Read() => [.. Adapters];
    }

    private sealed class FakeProber : ILineProber
    {
        public Func<Adapter, Task<ProbeResult>> Answer { get; set; } = _ => Task.FromResult(new ProbeResult(true, 4));
        public List<Guid> Probed { get; } = [];

        public Task<ProbeResult> ProbeAsync(Adapter adapter, CancellationToken cancel)
        {
            Probed.Add(adapter.Id);
            return Answer(adapter);
        }

        public void Forget(Guid adapter) { }
    }

    private readonly FakeSource _source = new();
    private readonly FakeProber _prober = new();
    private AppSettings _settings = new();
    private readonly AdapterMonitor _monitor;

    public AdapterMonitorTests() => _monitor = new AdapterMonitor(_source, _prober, () => _settings);

    private void Run(int fromSecond, int toSecond)
    {
        for (var second = fromSecond; second <= toSecond; second++) _monitor.Tick(TimeSpan.FromSeconds(second));
    }

    private Line Line(int number) => _monitor.Lines.Single(l => l.Id == Sample.Id(number));

    [Fact]
    public void A_working_adapter_is_online_with_its_ping_and_starts_unticked()
    {
        _source.Adapters.Add(Sample.Adapter(1));
        Run(0, 1);
        Assert.Equal(LineState.Online, Line(1).State);
        Assert.Equal(4, Line(1).PingMs);
        Assert.Equal(0, Line(1).LossPercent);
        Assert.False(Line(1).IsTicked);
    }

    [Fact]
    public void An_adapter_that_cannot_have_internet_is_listed_but_not_probed()
    {
        _source.Adapters.Add(Sample.Adapter(1) with { State = AdapterState.Disconnected });
        _source.Adapters.Add(Sample.Adapter(2) with { HasDefaultRoute = false });
        _source.Adapters.Add(Sample.Adapter(3) with { Address = null });
        Run(0, 3);
        Assert.Empty(_prober.Probed);
        Assert.Equal(["Disconnected", "No internet", "No internet"], _monitor.Lines.Select(l => l.Reason));
    }

    [Fact]
    public void Unplugging_shows_on_the_next_reading()
    {
        _source.Adapters.Add(Sample.Adapter(1));
        Run(0, 1);
        _source.Adapters[0] = Sample.Adapter(1) with { State = AdapterState.Disconnected, Address = null };
        Run(2, 2);
        Assert.Equal(LineState.Offline, Line(1).State);
        Assert.Equal("Disconnected", Line(1).Reason);
        Assert.Null(Line(1).PingMs);
    }

    [Fact]
    public void A_connection_plugged_in_later_appears_by_itself_and_leaves_when_pulled_out()
    {
        _source.Adapters.Add(Sample.Adapter(1));
        Run(0, 5);
        _source.Adapters.Add(Sample.Adapter(2, AdapterKind.Phone) with { IsUsb = true });
        Run(6, 7);
        Assert.Equal(LineState.Online, Line(2).State);
        Assert.Equal("Phone (USB)", Line(2).Name);
        _source.Adapters.RemoveAt(1);
        Run(8, 8);
        Assert.Single(_monitor.Lines);
    }

    [Fact]
    public void Ticked_lines_are_probed_every_second_and_others_every_ten()
    {
        _source.Adapters.Add(Sample.Adapter(1));
        _source.Adapters.Add(Sample.Adapter(2));
        _source.Adapters.Add(Sample.Adapter(3) with { IsMetered = true });
        _settings = _settings with { Ticked = [Sample.Id(1)] };
        Run(0, 59);
        Assert.Equal(60, _prober.Probed.Count(id => id == Sample.Id(1)));
        Assert.Equal(6, _prober.Probed.Count(id => id == Sample.Id(2)));
        Assert.Equal(1, _prober.Probed.Count(id => id == Sample.Id(3)));
    }

    [Fact]
    public void An_answer_from_before_the_cable_was_pulled_is_ignored()
    {
        var slow = new TaskCompletionSource<ProbeResult>();
        _prober.Answer = _ => slow.Task;
        _source.Adapters.Add(Sample.Adapter(1));
        Run(0, 0);
        _source.Adapters[0] = Sample.Adapter(1) with { State = AdapterState.Disconnected };
        Run(1, 1);
        slow.SetResult(new ProbeResult(true, 4));
        Run(2, 2);
        Assert.Equal(LineState.Offline, Line(1).State);
        Assert.Null(Line(1).PingMs);
    }

    [Fact]
    public void A_new_address_counts_as_a_new_connection()
    {
        _source.Adapters.Add(Sample.Adapter(1));
        Run(0, 1);
        _source.Adapters[0] = _source.Adapters[0] with { Address = System.Net.IPAddress.Parse("10.9.9.9") };
        Run(2, 2);
        Assert.False(Line(1).IsUsable);
        Run(3, 7);
        Assert.True(Line(1).IsUsable);
    }

    [Fact]
    public void Speed_comes_from_the_byte_counters()
    {
        _source.Adapters.Add(Sample.Adapter(1));
        Run(0, 0);
        _source.Adapters[0] = _source.Adapters[0] with { BytesReceived = 1_000_000 };
        Run(1, 1);
        Assert.Equal(8_000_000, Line(1).DownBps);
    }

    [Theory]
    [InlineData(AdapterState.TurnedOff, "Turned off in Windows")]
    [InlineData(AdapterState.NotPresent, "Not in use")]
    [InlineData(AdapterState.Failed, "Driver problem. Turn it off and on in Device Manager")]
    [InlineData(AdapterState.Waiting, "Not ready yet")]
    public void Every_listed_adapter_has_a_plain_reason(AdapterState state, string reason)
    {
        _source.Adapters.Add(Sample.Adapter(1) with { State = state });
        Run(0, 0);
        Assert.Equal(reason, Line(1).Reason);
    }
}
