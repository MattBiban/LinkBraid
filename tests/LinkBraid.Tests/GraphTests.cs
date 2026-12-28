using LinkBraid.App;
using LinkBraid.Core;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;

namespace LinkBraid.Tests;

public class GraphTests
{
    private static readonly GraphChoices Everything = new() { ShowTotal = true };

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static Line Line(int number, double down, double up = 0, double? ping = null, AdapterKind kind = AdapterKind.Ethernet) => new()
    {
        Adapter = Sample.Adapter(number, kind), Name = $"Line {number}", State = LineState.Online, DownBps = down * 1e6, UpBps = up * 1e6, PingMs = ping,
    };

    private static SpeedHistory History(params Line[][] seconds)
    {
        var history = new SpeedHistory();
        for (var i = 0; i < seconds.Length; i++) history.Add(S(i), seconds[i]);
        return history;
    }

    [Fact]
    public void Download_shows_one_series_per_line_and_the_total()
    {
        var series = History([Line(1, 24), Line(2, 39)], [Line(1, 20), Line(2, 30)]).Series(Everything);
        Assert.Equal(["Line 1", "Line 2", "All lines"], series.Select(s => s.Name));
        Assert.Equal([24, 20], series[0].Points.Select(p => p.Value));
        Assert.Equal([63, 50], series[2].Points.Select(p => p.Value));
    }

    [Fact]
    public void The_total_does_not_climb_from_zero_while_the_app_is_still_looking()
    {
        var looking = Line(1, 0) with { State = LineState.Checking };
        var total = History([looking], [Line(1, 24)], [Line(1, 20)]).Series(Everything).Single(s => s.Line is null);
        Assert.Equal([24, 20], total.Points.Select(p => p.Value));
    }

    [Fact]
    public void Lines_can_be_hidden_without_changing_the_colour_of_the_others_or_the_total()
    {
        var history = History([Line(1, 24), Line(2, 39)]);
        var before = history.Series(Everything);
        var after = history.Series(Everything with { Hidden = [Sample.Id(1)] });
        Assert.Equal(["Line 2", "All lines"], after.Select(s => s.Name));
        Assert.Equal(before[1].Colour, after[0].Colour);
        Assert.Equal(63, after[1].Points[0].Value);
    }

    [Fact]
    public void Download_and_upload_together_mark_upload_as_a_second_style()
    {
        var series = History([Line(1, 24, 3)]).Series(new GraphChoices { Metric = GraphMetric.Both, ShowTotal = false });
        Assert.Equal([("Line 1 down", false, 24.0), ("Line 1 up", true, 3.0)], series.Select(s => (s.Name, s.Dashed, s.Points[0].Value)));
    }

    [Fact]
    public void Ping_has_no_total_because_ping_is_never_combined()
    {
        var series = History([Line(1, 0, 0, 4), Line(2, 0, 0, 9)]).Series(Everything with { Metric = GraphMetric.Ping });
        Assert.Equal([("Line 1", 4.0), ("Line 2", 9.0)], series.Select(s => (s.Name, s.Points[0].Value)));
    }

    [Fact]
    public void The_total_does_not_count_a_vpn_twice()
    {
        var series = History([Line(1, 24), Line(2, 24, kind: AdapterKind.Vpn)]).Series(Everything);
        Assert.Equal(24, series[^1].Points[0].Value);
    }

    [Fact]
    public void Only_the_chosen_time_range_is_shown()
    {
        var history = new SpeedHistory();
        for (var second = 0; second <= 2000; second++) history.Add(S(second), [Line(1, second)]);
        Assert.Equal(1940, history.Series(Everything with { Minutes = 1 })[0].Points[0].Value);
        Assert.Equal(1700, history.Series(Everything with { Minutes = 5 })[0].Points[0].Value);
        Assert.Equal(1100, history.Series(Everything with { Minutes = 15 })[0].Points[0].Value);
    }

    [Fact]
    public void A_line_that_was_away_leaves_a_gap_instead_of_a_slope()
    {
        var history = History([Line(1, 10), Line(2, 5)], [Line(1, 10)], [Line(1, 10)], [Line(1, 10)], [Line(1, 10), Line(2, 5)]);
        var gap = history.Series(Everything)[1].Points;
        Assert.Equal([5, double.NaN, 5], gap.Select(p => p.Value));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.7, 1)]
    [InlineData(17, 20)]
    [InlineData(41, 50)]
    [InlineData(63, 100)]
    [InlineData(940, 1000)]
    public void The_scale_ends_on_a_round_number(double highest, double expected) => Assert.Equal(expected, SpeedHistory.RoundUp(highest));
}
