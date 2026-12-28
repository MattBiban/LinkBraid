using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;

namespace LinkBraid.Core;

/// <summary>One adapter together with how well it is working right now.</summary>
public sealed record Line
{
    public required Adapter Adapter { get; init; }
    public required string Name { get; init; }
    public LineState State { get; init; }

    /// <summary>Healthy enough to send traffic to.</summary>
    public bool IsUsable { get; init; }

    public bool IsTicked { get; init; }
    public double? PingMs { get; init; }
    public double? LossPercent { get; init; }
    public int LostProbes { get; init; }
    public double DownBps { get; init; }
    public double UpBps { get; init; }
    public double CapacityBps { get; init; }

    public Guid Id => Adapter.Id;
    public bool IsOnline => State == LineState.Online;

    /// <summary>Why this adapter has no working internet, in plain words.</summary>
    public string Reason => Adapter.Kind == AdapterKind.BuiltIn ? $"{Status}, part of Windows" : Status;

    private string Status => Adapter.State switch
    {
        AdapterState.TurnedOff => "Turned off in Windows",
        AdapterState.Failed => "Driver problem. Turn it off and on in Device Manager",
        AdapterState.NotPresent => "Not in use",
        AdapterState.Disconnected => "Disconnected",
        AdapterState.Waiting => "Not ready yet",
        _ when State == LineState.Checking => "Checking for internet",
        _ when State == LineState.Online => "Connected",
        _ when Adapter.NeedsSignIn => "Needs you to sign in to the network",
        _ => "No internet",
    };
}
