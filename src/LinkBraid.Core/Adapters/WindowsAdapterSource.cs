using System.Collections.Concurrent;
using LinkBraid.Core.MainConnection;
using LinkBraid.Core.Windows;
using Microsoft.Win32;

namespace LinkBraid.Core.Adapters;

/// <summary>Reads every adapter from Windows, except loopback and Windows' internal filter entries. Only reads, never changes anything.</summary>
/// <param name="readNetworkNames">Replaces the question to Windows in tests.</param>
public sealed class WindowsAdapterSource(Func<Dictionary<Guid, string>>? readNetworkNames = null) : IAdapterSource
{
    private const uint AddressIsReady = 4;
    private const uint TurnedOff = 2;
    private const string NetworkKey = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}";
    private const int NamesRefreshEvery = 5;

    private readonly ConcurrentDictionary<Guid, string?> _deviceIds = new();
    private readonly WindowsInterfaceMetrics _metrics = new();
    private volatile Dictionary<Guid, string> _networkNames = [];
    private Task _readingNames = Task.CompletedTask;
    private string _connected = "";
    private int _readsSinceNames;

    public IReadOnlyList<Adapter> Read()
    {
        var addresses = IpHelper.Addresses().Where(a => a.DuplicateState == AddressIsReady && !IsSelfAssigned(a))
            .ToLookup(a => a.Luid, a => a.IPv4Address);
        // A prefix of 1 covers VPNs that replace the default route with two halves of the internet.
        var routes = IpHelper.Routes().Where(r => r.PrefixLength <= 1).OrderBy(r => r.Metric).ToLookup(r => r.Luid);
        var rows = IpHelper.Interfaces().Where(r => !r.IsFilter && !r.IsLoopback).ToList();
        RefreshNames(rows, addresses);

        return [.. rows.Select(row =>
        {
            var deviceId = _deviceIds.GetOrAdd(row.Id, ReadDeviceId);
            var hasRoute = routes[row.Luid].Any();
            var route = hasRoute ? routes[row.Luid].First() : default;
            var gateway = hasRoute && route.NextHop.Address != 0 ? route.NextHop.IPv4Address : null;
            // Windows shows a driver that failed to start as turned off, so ask Device Manager which of the two it is.
            var problem = row.AdminStatus == TurnedOff && deviceId is not null ? DeviceProblem.Read(deviceId) : 0;
            var state = AdapterClassifier.State(row.OperationalStatus, row.AdminStatus, problem);
            var hint = state == AdapterState.Connected ? IpHelper.Hint(row.Index) : default;
            return new Adapter
            {
                Id = row.Id,
                Index = row.Index,
                Luid = row.Luid,
                WindowsName = row.Alias,
                Description = row.Description,
                Kind = AdapterClassifier.Classify(row.Type, row.PhysicalMedium, deviceId, row.Description, row.IsHardware),
                IsUsb = AdapterClassifier.IsUsb(deviceId),
                State = state,
                Address = addresses[row.Luid].FirstOrDefault(),
                Gateway = gateway,
                HasDefaultRoute = hasRoute,
                RouteMetric = route.Metric,
                InterfaceMetric = hasRoute ? _metrics.Read(row.Luid)?.Metric ?? 0 : 0,
                NetworkName = _networkNames.GetValueOrDefault(row.Id),
                IsMetered = hint.IsMetered,
                NeedsSignIn = hint.NeedsSignIn,
                BytesReceived = row.InOctets,
                BytesSent = row.OutOctets,
            };
        })];
    }

    /// <summary>Asks in the background: Windows can take seconds to answer while a network is changing, exactly when readings matter most.</summary>
    private void RefreshNames(List<IpHelper.InterfaceRow> rows, ILookup<ulong, System.Net.IPAddress> addresses)
    {
        var connected = string.Join(' ', rows.Where(r => r.OperationalStatus == 1).Select(r => $"{r.Id}{addresses[r.Luid].FirstOrDefault()}"));
        if (connected == _connected && ++_readsSinceNames < NamesRefreshEvery || !_readingNames.IsCompleted) return;
        _connected = connected;
        _readsSinceNames = 0;
        _readingNames = Task.Run(() => _networkNames = (readNetworkNames ?? NetworkNames.Read)());
    }

    /// <summary>169.254.x.x is what Windows picks by itself when no router answered.</summary>
    private static bool IsSelfAssigned(IpHelper.AddressRow row) => row.IPv4Address.GetAddressBytes() is [169, 254, ..];

    private static string? ReadDeviceId(Guid id) => Registry.GetValue($@"{NetworkKey}\{id:B}\Connection", "PnpInstanceID", null) as string;
}
