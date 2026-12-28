using LinkBraid.Core.Health;

namespace LinkBraid.Tests;

public class ProbeScheduleTests
{
    [Theory]
    [InlineData(true, false, false, 1)]
    [InlineData(true, true, false, 1)]
    [InlineData(false, false, false, 10)]
    [InlineData(false, true, false, 60)]
    [InlineData(false, true, true, 1)] // something just changed, so find out quickly
    public void Interval_saves_data_on_unticked_lines(bool ticked, bool metered, bool unsettled, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), ProbeSchedule.Interval(ticked, metered, unsettled));

    [Fact]
    public void A_line_is_unsettled_while_its_state_may_be_about_to_change()
    {
        var health = new LineHealth();
        health.Connected();
        Assert.True(health.IsUnsettled);
        health.Record(true);
        Assert.False(health.IsUnsettled);
        health.Record(false);
        Assert.True(health.IsUnsettled);
        health.Record(false);
        health.Record(false);
        Assert.False(health.IsUnsettled); // down and staying down
        health.Record(true);
        Assert.True(health.IsUnsettled);
    }
}
