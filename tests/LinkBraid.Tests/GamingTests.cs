using LinkBraid.Core.MainConnection;

namespace LinkBraid.Tests;

public class GamingTests
{
    private static double?[] Pings(params double?[] pattern) => [.. Enumerable.Range(0, 80).Select(i => pattern[i % pattern.Length])];

    private static double?[] WithLost(double?[] pings, int lost)
    {
        for (var i = 0; i < lost; i++) pings[i * 7] = null;
        return pings;
    }

    [Fact]
    public void The_steadiest_line_wins_over_the_lowest_average()
    {
        var pings = new Dictionary<Guid, IReadOnlyList<double?>> { [Sample.Id(1)] = Pings(5, 25, 5, 9), [Sample.Id(2)] = Pings(14, 15) };
        Assert.Equal(Sample.Id(2), SteadyTest.Pick(pings));
    }

    [Fact]
    public void The_score_is_median_plus_twice_the_jitter() => Assert.Equal(11 + 2 * 2, SteadyTest.Score(Pings(10, 12)));

    [Fact]
    public void A_line_that_loses_packets_is_ruled_out_when_another_loses_fewer()
    {
        var pings = new Dictionary<Guid, IReadOnlyList<double?>> { [Sample.Id(1)] = WithLost(Pings(5), 2), [Sample.Id(2)] = Pings(40) };
        Assert.Equal(Sample.Id(2), SteadyTest.Pick(pings));
    }

    [Fact]
    public void If_every_line_loses_packets_the_one_that_loses_least_stays()
    {
        var pings = new Dictionary<Guid, IReadOnlyList<double?>> { [Sample.Id(1)] = WithLost(Pings(5), 8), [Sample.Id(2)] = WithLost(Pings(40), 3) };
        Assert.Equal(Sample.Id(2), SteadyTest.Pick(pings));
    }

    [Fact]
    public void A_line_that_never_answered_cannot_win()
    {
        var pings = new Dictionary<Guid, IReadOnlyList<double?>> { [Sample.Id(1)] = Pings([null]), [Sample.Id(2)] = Pings(300) };
        Assert.Equal(Sample.Id(2), SteadyTest.Pick(pings));
    }

    private static List<string?> Watch(double normal, IEnumerable<(double? Ping, int Lost)> seconds)
    {
        var watch = new GamingWatch(normal);
        return [.. seconds.Select((s, i) => watch.Update(TimeSpan.FromSeconds(i), "Ethernet", s.Ping, s.Lost))];
    }

    [Fact]
    public void A_high_ping_for_five_seconds_gives_a_warning_that_goes_away_again()
    {
        var warnings = Watch(4, Enumerable.Range(0, 20).Select(i => ((double?)(i is >= 3 and < 12 ? 40 : 5), 0)));
        Assert.All(warnings.Take(8), Assert.Null);
        Assert.Contains("ping", warnings[8]);
        Assert.Null(warnings[12]);
    }

    [Fact]
    public void A_short_spike_gives_no_warning() =>
        Assert.All(Watch(4, Enumerable.Range(0, 20).Select(i => ((double?)(i % 5 == 0 ? 4 : 90), 0))), Assert.Null);

    [Fact]
    public void New_lost_packets_give_a_warning_but_old_ones_do_not()
    {
        var warnings = Watch(4, Enumerable.Range(0, 40).Select(i => ((double?)4, i < 10 ? 3 : 4)));
        Assert.All(warnings.Take(10), Assert.Null);
        Assert.Contains("losing", warnings[10]);
        Assert.Null(warnings[39]);
    }
}
