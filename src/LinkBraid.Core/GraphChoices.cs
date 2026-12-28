using System.Collections.Immutable;

namespace LinkBraid.Core;

public enum GraphMetric { Download, Upload, Both, Ping }

/// <summary>What the user wants to see in the graph.</summary>
public sealed record GraphChoices
{
    public GraphMetric Metric { get; init; }
    public int Minutes { get; init; } = 1;
    public bool ShowTotal { get; init; } = true;
    public ImmutableHashSet<Guid> Hidden { get; init => field = value ?? []; } = [];
}
