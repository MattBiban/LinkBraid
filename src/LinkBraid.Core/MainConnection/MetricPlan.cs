namespace LinkBraid.Core.MainConnection;

/// <summary>What a default route costs. Windows sends new traffic to the lowest sum.</summary>
/// <param name="InterfaceMetric">The adapter's own value, before this app changed anything.</param>
public sealed record RouteCost(Guid Adapter, uint InterfaceMetric, uint RouteMetric, bool RunsOverAnotherLine)
{
    public uint Total => InterfaceMetric + RouteMetric;
}

/// <summary>Works out the fewest metric changes that put one line first.</summary>
public static class MetricPlan
{
    // Below what Windows gives a cable or WiFi by itself, so a line plugged in later does not overtake the main one.
    private const uint PreferredCost = 10;

    public static Dictionary<Guid, uint> For(IReadOnlyList<RouteCost> routes, Guid main)
    {
        var plan = new Dictionary<Guid, uint>();
        if (routes.FirstOrDefault(r => r.Adapter == main) is not { } first) return plan;

        var others = routes.Where(r => r != first && (first.RunsOverAnotherLine || !r.RunsOverAnotherLine)).ToList();
        if (others.Count == 0 || others.All(o => o.Total > first.Total)) return plan;

        // An active VPN that is not the main choice keeps its place in front. Passing it would send traffic around it.
        var linesBest = Math.Min(first.Total, others.Min(o => o.Total));
        var vpns = routes.Except(others).Where(r => r != first && r.Total <= linesBest).ToList();
        var cost = vpns.Count > 0 ? Math.Max(PreferredCost, vpns.Max(v => v.Total) + 1) : PreferredCost;
        cost = Math.Max(cost, first.RouteMetric + 1);
        plan[main] = cost - first.RouteMetric;

        var closest = others.Min(o => o.Total);
        if (closest > cost) return plan;
        foreach (var other in others) plan[other.Adapter] = other.InterfaceMetric + (cost + 1 - closest);
        return plan;
    }
}
