using LinkBraid.Core.Health;

namespace LinkBraid.Tests;

public class PingStatsTests
{
    [Fact]
    public void Ping_is_the_middle_of_the_last_five_so_one_spike_does_not_show()
    {
        var stats = new PingStats();
        foreach (var ping in new double?[] { 90, 4, 5, 200, 4, 6 }) stats.Add(ping);
        Assert.Equal(5, stats.PingMs);
    }

    [Fact]
    public void Loss_is_the_share_of_lost_probes_in_the_last_sixty()
    {
        var stats = new PingStats();
        stats.Add(null);
        for (var i = 0; i < 57; i++) stats.Add(4);
        stats.Add(null);
        stats.Add(null);
        Assert.Equal(5, stats.LossPercent);
        stats.Add(4); // pushes the first loss out
        Assert.Equal(2 * 100.0 / 60, stats.LossPercent!.Value, 3);
    }

    [Fact]
    public void Nothing_is_shown_before_the_first_probe()
    {
        var stats = new PingStats();
        Assert.Null(stats.PingMs);
        Assert.Null(stats.LossPercent);
    }
}
