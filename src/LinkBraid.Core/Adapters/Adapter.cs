using System.Net;

namespace LinkBraid.Core.Adapters;

public enum AdapterKind { Ethernet, WiFi, Phone, Modem, UsbEthernet, Bluetooth, Vpn, Virtual, BuiltIn }

public enum AdapterState { Connected, Disconnected, TurnedOff, Failed, NotPresent, Waiting }

/// <summary>One network adapter as Windows reported it at one moment.</summary>
public sealed record Adapter
{
    public required Guid Id { get; init; }
    public uint Index { get; init; }
    public ulong Luid { get; init; }
    public required string WindowsName { get; init; }
    public string Description { get; init; } = "";
    public AdapterKind Kind { get; init; }
    public bool IsUsb { get; init; }
    public AdapterState State { get; init; }

    public IPAddress? Address { get; init; }
    public IPAddress? Gateway { get; init; }

    /// <summary>Some VPNs and modems have a default route without a gateway address, so this is tracked by itself.</summary>
    public bool HasDefaultRoute { get; init; }

    public uint InterfaceMetric { get; init; }
    public uint RouteMetric { get; init; }

    public string? NetworkName { get; init; }
    public bool IsMetered { get; init; }
    public bool NeedsSignIn { get; init; }
    public ulong BytesReceived { get; init; }
    public ulong BytesSent { get; init; }

    /// <summary>Windows sends new traffic to the default route with the lowest cost.</summary>
    public uint DefaultRouteCost => InterfaceMetric + RouteMetric;

    public bool CanHaveInternet => State == AdapterState.Connected && Address is not null && HasDefaultRoute;
    public bool MayUseMobileData => IsMetered || Kind is AdapterKind.Phone or AdapterKind.Modem;
    public bool RunsOverAnotherLine => Kind is AdapterKind.Vpn or AdapterKind.Virtual;
}

public interface IAdapterSource
{
    IReadOnlyList<Adapter> Read();
}
