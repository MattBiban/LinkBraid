using LinkBraid.Core.Adapters;
using LinkBraid.Core.MainConnection;
using LinkBraid.Core.Restoring;

namespace LinkBraid.Tests;

public class MetricPlanTests
{
    private static RouteCost Route(int number, uint interfaceMetric, uint routeMetric = 0, bool vpn = false) => new(Sample.Id(number), interfaceMetric, routeMetric, vpn);

    /// <summary>The order Windows would use after the plan, best first.</summary>
    private static List<int> Order(IReadOnlyList<RouteCost> routes, int main)
    {
        var plan = MetricPlan.For(routes, Sample.Id(main));
        return [.. routes.OrderBy(r => (plan.TryGetValue(r.Adapter, out var metric) ? metric : r.InterfaceMetric) + r.RouteMetric).Select(r => (int)r.Adapter.ToByteArray()[0])];
    }

    [Fact]
    public void The_line_that_is_already_first_needs_no_change() => Assert.Empty(MetricPlan.For([Route(1, 25), Route(2, 45)], Sample.Id(1)));

    [Fact]
    public void The_main_line_goes_first_and_the_others_are_not_touched()
    {
        var plan = MetricPlan.For([Route(1, 25), Route(2, 45), Route(3, 35)], Sample.Id(2));
        Assert.Equal([Sample.Id(2)], plan.Keys);
        Assert.Equal([2, 1, 3], Order([Route(1, 25), Route(2, 45), Route(3, 35)], 2));
    }

    [Fact]
    public void A_fixed_address_with_a_high_route_cost_still_goes_first_and_the_others_keep_their_order() =>
        Assert.Equal([2, 3, 1], Order([Route(1, 45), Route(2, 25, 256), Route(3, 25)], 2));

    [Fact]
    public void Lines_with_very_low_metrics_are_moved_behind_in_order() => Assert.Equal([3, 1, 2], Order([Route(1, 1), Route(2, 2), Route(3, 50)], 3));

    [Theory]
    [InlineData(1u)]
    [InlineData(5u)]
    [InlineData(15u)]
    public void An_active_vpn_stays_in_front_so_it_is_never_bypassed(uint vpnMetric) =>
        Assert.Equal([3, 2, 1], Order([Route(1, 25), Route(2, 45), Route(3, vpnMetric, vpn: true)], 2));

    [Fact]
    public void A_vpn_that_i_choose_as_main_goes_first() => Assert.Equal(3, Order([Route(1, 25), Route(2, 45), Route(3, 60, vpn: true)], 3)[0]);

    [Fact]
    public void An_unknown_line_changes_nothing() => Assert.Empty(MetricPlan.For([Route(1, 25)], Sample.Id(9)));

    private sealed class FakeMetrics : IInterfaceMetrics
    {
        public Dictionary<ulong, (bool IsAutomatic, uint Metric)> Values { get; } = [];
        public int Writes { get; private set; }
        public (bool IsAutomatic, uint Metric)? Read(ulong luid) => Values.TryGetValue(luid, out var value) ? value : null;

        public void Write(ulong luid, bool isAutomatic, uint metric)
        {
            Writes++;
            // Windows works out its own value again when the metric is automatic.
            Values[luid] = (isAutomatic, isAutomatic ? (uint)luid * 10 + 15 : metric);
        }
    }

    private readonly FakeMetrics _windows = new();
    private readonly List<Adapter> _adapters = [];

    private MetricSwitcher Switcher(params int[] numbers)
    {
        foreach (var number in numbers)
        {
            _adapters.Add(Sample.Adapter(number) with { Luid = (ulong)number, RouteMetric = 0 });
            _windows.Values[(ulong)number] = (true, (uint)number * 10 + 15);
        }

        return new MetricSwitcher(_windows, () => _adapters);
    }

    private int First() => _adapters.MinBy(a => _windows.Values[a.Luid].Metric)!.Id.ToByteArray()[0];

    [Fact]
    public void Switching_back_and_forth_and_restoring_leaves_everything_as_it_was()
    {
        var switcher = Switcher(1, 2, 3);
        var before = _windows.Values.ToDictionary();
        foreach (var main in new[] { 2, 3, 1, 3 })
        {
            switcher.SetMain(Sample.Id(main));
            Assert.Equal(main, First());
        }

        switcher.Restore();
        Assert.Equal(before, _windows.Values);
    }

    [Fact]
    public void Setting_the_same_main_line_again_writes_nothing()
    {
        var switcher = Switcher(1, 2);
        switcher.SetMain(Sample.Id(2));
        var writes = _windows.Writes;
        switcher.SetMain(Sample.Id(2));
        Assert.Equal(writes, _windows.Writes);
    }

    [Fact]
    public void Restoring_skips_a_line_that_was_unplugged()
    {
        var switcher = Switcher(1, 2);
        switcher.SetMain(Sample.Id(2));
        _windows.Values.Remove(2);
        switcher.Restore();
        Assert.False(_windows.Values.ContainsKey(2));
        Assert.Equal((true, 25u), _windows.Values[1]);
    }

    [Fact]
    public void Leftovers_of_a_crash_can_be_put_back_from_the_saved_values()
    {
        Switcher(1, 2).SetMain(Sample.Id(2));
        var saved = new[] { new SavedMetric(Sample.Id(1), 1, true, 25), new SavedMetric(Sample.Id(2), 2, true, 35) };
        Assert.True(MetricSwitcher.NeedsRestore(_windows, saved));
        MetricSwitcher.Restore(_windows, saved);
        Assert.False(MetricSwitcher.NeedsRestore(_windows, saved));
        Assert.Equal((true, 35u), _windows.Values[2]);
    }

    [Fact]
    public void The_real_metrics_of_this_pc_can_be_read()
    {
        var windows = new WindowsInterfaceMetrics();
        foreach (var adapter in new WindowsAdapterSource().Read().Where(a => a.CanHaveInternet)) Assert.True(windows.Read(adapter.Luid) is { Metric: > 0 and < 10000 });
    }
}
