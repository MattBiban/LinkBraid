using LinkBraid.Core.Adapters;
using LinkBraid.Core.Restoring;

namespace LinkBraid.Core.MainConnection;

public interface IInterfaceMetrics
{
    /// <summary>Null when the adapter is gone.</summary>
    (bool IsAutomatic, uint Metric)? Read(ulong luid);

    void Write(ulong luid, bool isAutomatic, uint metric);
}

/// <summary>Makes a line the Windows default by changing IPv4 interface metrics, and puts the old values back.</summary>
public sealed class MetricSwitcher(IInterfaceMetrics windows, Func<IReadOnlyList<Adapter>> readAdapters)
{
    private readonly Dictionary<Guid, SavedMetric> _originals = [];

    public void SetMain(Guid main)
    {
        var adapters = readAdapters().Where(a => a.CanHaveInternet).ToList();
        foreach (var saved in Save(windows, adapters)) _originals.TryAdd(saved.Adapter, saved);

        var known = adapters.Where(a => _originals.ContainsKey(a.Id)).ToList();
        var plan = MetricPlan.For([.. known.Select(a => new RouteCost(a.Id, _originals[a.Id].Metric, a.RouteMetric, a.RunsOverAnotherLine))], main);
        foreach (var adapter in known)
        {
            var original = _originals[adapter.Id];
            if (plan.TryGetValue(adapter.Id, out var metric)) Write(windows, original with { IsAutomatic = false, Metric = metric });
            else Write(windows, original);
        }
    }

    public void Restore()
    {
        Restore(windows, _originals.Values);
        _originals.Clear();
    }

    public static IEnumerable<SavedMetric> Save(IInterfaceMetrics windows, IEnumerable<Adapter> adapters) =>
        from adapter in adapters
        let now = windows.Read(adapter.Luid)
        where now is not null
        select new SavedMetric(adapter.Id, adapter.Luid, now.Value.IsAutomatic, now.Value.Metric);

    public static bool NeedsRestore(IInterfaceMetrics windows, IEnumerable<SavedMetric> saved) => saved.Any(s => !IsAlready(windows, s) && windows.Read(s.Luid) is not null);

    public static void Restore(IInterfaceMetrics windows, IEnumerable<SavedMetric> saved)
    {
        foreach (var original in saved) Write(windows, original);
    }

    private static void Write(IInterfaceMetrics windows, SavedMetric wanted)
    {
        if (windows.Read(wanted.Luid) is null || IsAlready(windows, wanted)) return;
        windows.Write(wanted.Luid, wanted.IsAutomatic, wanted.Metric);
    }

    /// <summary>An automatic metric is chosen by Windows, so its number may differ.</summary>
    private static bool IsAlready(IInterfaceMetrics windows, SavedMetric wanted) =>
        windows.Read(wanted.Luid) is { } now && now.IsAutomatic == wanted.IsAutomatic && (now.IsAutomatic || now.Metric == wanted.Metric);
}
