using LinkBraid.Core.Health;

namespace LinkBraid.Tests;

public class LineHealthTests
{
    private static LineHealth Online()
    {
        var health = new LineHealth();
        health.Connected();
        health.Record(true);
        return health;
    }

    private static void Record(LineHealth health, bool good, int times)
    {
        for (var i = 0; i < times; i++) health.Record(good);
    }

    [Fact]
    public void A_new_connection_is_online_and_usable_after_one_good_probe()
    {
        var health = new LineHealth();
        Assert.Equal(LineState.Offline, health.State);
        health.Connected();
        Assert.Equal(LineState.Checking, health.State);
        health.Record(true);
        Assert.Equal(LineState.Online, health.State);
        Assert.True(health.IsUsable);
    }

    [Fact]
    public void Two_failures_are_forgiven_and_the_third_takes_it_down()
    {
        var health = Online();
        Record(health, false, 2);
        Assert.Equal(LineState.Online, health.State);
        health.Record(true);
        Record(health, false, 2);
        Assert.Equal(LineState.Online, health.State);
        health.Record(false);
        Assert.Equal(LineState.NoInternet, health.State);
        Assert.False(health.IsUsable);
    }

    [Fact]
    public void A_line_that_went_down_needs_five_good_probes_in_a_row()
    {
        var health = Online();
        Record(health, false, 3);
        Record(health, true, 4);
        health.Record(false);
        Record(health, true, 4);
        Assert.Equal(LineState.NoInternet, health.State);
        health.Record(true);
        Assert.Equal(LineState.Online, health.State);
        Assert.True(health.IsUsable);
    }

    [Fact]
    public void A_disconnect_takes_it_down_at_once()
    {
        var health = Online();
        health.Disconnected();
        Assert.Equal(LineState.Offline, health.State);
        Assert.False(health.IsUsable);
    }

    [Fact]
    public void A_replugged_line_shows_online_first_and_is_usable_after_five_good_probes()
    {
        var health = Online();
        health.Disconnected();
        health.Connected();
        health.Record(true);
        Assert.Equal(LineState.Online, health.State);
        Assert.False(health.IsUsable);
        Record(health, true, 4);
        Assert.True(health.IsUsable);
    }

    [Fact]
    public void A_connected_line_that_never_answers_has_no_internet()
    {
        var health = new LineHealth();
        health.Connected();
        Record(health, false, 3);
        Assert.Equal(LineState.NoInternet, health.State);
    }
}
