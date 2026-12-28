using System.Net;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;

namespace LinkBraid.Tests;

public class LineProberTests
{
    private static readonly IPAddress Main = IPAddress.Parse("1.1.1.1");
    private static readonly IPAddress Backup = IPAddress.Parse("8.8.8.8");
    private static readonly IPAddress GameServer = IPAddress.Parse("203.0.113.5");

    private sealed class FakePinger(Func<IPAddress, double?> answer) : IPinger
    {
        public List<IPAddress> Asked { get; } = [];

        public Task<double?> PingAsync(Adapter from, IPAddress target, TimeSpan timeout, CancellationToken cancel)
        {
            Asked.Add(target);
            return Task.FromResult(answer(target));
        }
    }

    private readonly Adapter _adapter = Sample.Adapter(1);

    [Fact]
    public async Task A_quick_answer_needs_no_second_opinion()
    {
        var icmp = new FakePinger(_ => 4);
        var result = await new LineProber(icmp, new FakePinger(_ => null)).ProbeAsync(_adapter, default);
        Assert.Equal(new ProbeResult(true, 4), result);
        Assert.Equal([Main], icmp.Asked);
    }

    [Fact]
    public async Task If_only_the_target_is_silent_the_probe_is_lost_but_the_line_is_alive()
    {
        var icmp = new FakePinger(target => target.Equals(Backup) ? 6 : null);
        var result = await new LineProber(icmp, new FakePinger(_ => null)).ProbeAsync(_adapter, default);
        Assert.Equal(new ProbeResult(true, null), result);
    }

    [Fact]
    public async Task A_network_that_blocks_ping_is_measured_by_connect_time()
    {
        var icmp = new FakePinger(_ => null);
        var prober = new LineProber(icmp, new FakePinger(_ => 12));
        for (var i = 0; i < 3; i++) Assert.Equal(new ProbeResult(true, 12), await prober.ProbeAsync(_adapter, default));
        icmp.Asked.Clear();
        Assert.Equal(new ProbeResult(true, 12), await prober.ProbeAsync(_adapter, default));
        Assert.Empty(icmp.Asked);
    }

    [Fact]
    public async Task A_sign_in_page_does_not_count_as_internet()
    {
        var prober = new LineProber(new FakePinger(_ => null), new FakePinger(_ => 3));
        Assert.False((await prober.ProbeAsync(_adapter with { NeedsSignIn = true }, default)).Alive);
    }

    [Fact]
    public async Task A_line_that_used_to_answer_ping_is_dead_when_ping_stops()
    {
        double? answer = 4;
        var prober = new LineProber(new FakePinger(_ => answer), new FakePinger(_ => 3));
        await prober.ProbeAsync(_adapter, default);
        answer = null;
        Assert.Equal(new ProbeResult(false, null), await prober.ProbeAsync(_adapter, default));
    }

    [Fact]
    public async Task A_game_server_that_never_answers_is_replaced_and_reported()
    {
        var prober = new LineProber(new FakePinger(target => target.Equals(GameServer) ? null : 7), new FakePinger(_ => null)) { Target = GameServer };
        for (var i = 0; i < 5; i++)
        {
            Assert.False(prober.TargetIsSilent);
            Assert.Equal(new ProbeResult(true, null), await prober.ProbeAsync(_adapter, default));
        }

        Assert.True(prober.TargetIsSilent);
        Assert.Equal(new ProbeResult(true, 7), await prober.ProbeAsync(_adapter, default));
    }

    [Fact]
    public async Task A_game_server_that_answers_is_the_ping_shown()
    {
        var prober = new LineProber(new FakePinger(target => target.Equals(GameServer) ? 31 : 7), new FakePinger(_ => null)) { Target = GameServer };
        Assert.Equal(new ProbeResult(true, 31), await prober.ProbeAsync(_adapter, default));
    }
}
