using System.Net;
using LinkBraid.Core.Adapters;

namespace LinkBraid.Tests;

/// <summary>Builds adapters for tests. Number 1 gets the address 10.0.0.1, and so on.</summary>
internal static class Sample
{
    public static Guid Id(int number) => new(number, 0, 0, new byte[8]);

    public static Adapter Adapter(int number, AdapterKind kind = AdapterKind.Ethernet, string? name = null) => new()
    {
        Id = Id(number),
        Index = (uint)number,
        WindowsName = name ?? $"Line {number}",
        Description = "Test adapter",
        Kind = kind,
        State = AdapterState.Connected,
        Address = IPAddress.Parse($"10.0.0.{number}"),
        HasDefaultRoute = true,
    };
}
