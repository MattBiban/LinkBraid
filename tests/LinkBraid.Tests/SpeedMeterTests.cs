using LinkBraid.Core.Health;

namespace LinkBraid.Tests;

public class SpeedMeterTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Speed_is_bytes_since_the_last_reading_in_bits_per_second()
    {
        var meter = new SpeedMeter();
        meter.Add(S(0), 1_000, 500);
        Assert.Equal(0, meter.DownBps);
        meter.Add(S(2), 2_001_000, 250_500);
        Assert.Equal(8_000_000, meter.DownBps);
        Assert.Equal(1_000_000, meter.UpBps);
    }

    [Fact]
    public void A_counter_that_restarts_reads_as_zero_not_as_a_huge_number()
    {
        var meter = new SpeedMeter();
        meter.Add(S(0), 5_000_000, 5_000_000);
        meter.Add(S(1), 100, 100);
        Assert.Equal(0, meter.DownBps);
        Assert.Equal(0, meter.UpBps);
    }

    [Fact]
    public void Capacity_is_the_best_five_second_average_and_is_forgotten_after_ten_minutes()
    {
        var meter = new SpeedMeter();
        ulong bytes = 0;
        for (var second = 0; second <= 5; second++) meter.Add(S(second), bytes += 1_000_000, 0);
        Assert.Equal(8_000_000, meter.CapacityBps, 1);
        for (var second = 6; second <= 300; second++) meter.Add(S(second), bytes, 0);
        Assert.Equal(8_000_000, meter.CapacityBps, 1);
        for (var second = 301; second <= 620; second++) meter.Add(S(second), bytes, 0);
        Assert.Equal(0, meter.CapacityBps, 1);
    }

    [Fact]
    public void A_one_second_burst_is_not_taken_as_capacity()
    {
        var meter = new SpeedMeter();
        meter.Add(S(0), 0, 0);
        meter.Add(S(1), 5_000_000, 0);
        for (var second = 2; second <= 6; second++) meter.Add(S(second), 5_000_000, 0);
        Assert.Equal(8_000_000, meter.CapacityBps, 1);
    }
}
