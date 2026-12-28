namespace LinkBraid.Core.Health;

public static class ProbeSchedule
{
    public static TimeSpan Interval(bool ticked, bool metered, bool unsettled) => TimeSpan.FromSeconds(
        ticked || unsettled ? 1 : metered ? 60 : 10);
}
