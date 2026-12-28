using LinkBraid.App;

namespace LinkBraid.Tests;

public class GraphLayoutTests
{
    [Fact]
    public void Labels_that_fit_stay_where_they_want_to_be() => Assert.Equal([10, 50, 90], SpeedGraph.Spread([10, 50, 90], 18, 0, 100));

    [Fact]
    public void Labels_that_collide_share_the_space_around_them() => Assert.Equal([41, 59, 100], SpeedGraph.Spread([50, 50, 100], 18, 0, 200));

    [Fact]
    public void Labels_never_overlap_or_leave_the_graph()
    {
        foreach (var wanted in new double[][] { [0, 0, 0, 0], [100, 100, 100, 100], [5, 90, 95, 99] })
        {
            var places = SpeedGraph.Spread(wanted, 18, 0, 100);
            Assert.All(places, y => Assert.InRange(y, 0, 100));
            Assert.All(places.Zip(places.Skip(1)), pair => Assert.True(pair.Second - pair.First > 17.99));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.7)]
    [InlineData(17)]
    [InlineData(52)]
    [InlineData(80)]
    [InlineData(101)]
    [InlineData(940)]
    public void The_scale_clears_the_highest_value_without_wasting_half_the_height(double highest)
    {
        var top = SpeedGraph.ScaleStep(highest, out var steps) * steps;
        Assert.InRange(steps, 3, 5);
        Assert.True(top > highest);
        Assert.True(highest < 1 || top < highest * 1.6);
    }
}
